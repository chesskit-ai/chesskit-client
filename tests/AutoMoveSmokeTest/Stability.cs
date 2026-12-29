using ChessKit;
using System.Reflection;
using System.Drawing.Imaging;
using System.Diagnostics;
using Rect = OpenCvSharp.Rect;
using OpenCvSharp.Extensions;

internal static partial class Program
{
    private const BindingFlags Internal = BindingFlags.Static | BindingFlags.NonPublic;
    private static object? InvokeApp(string method, params object?[] args) =>
        App.GetMethod(method, Internal)!.Invoke(null, args);
    private static void SetApp(string name, object? value)
    {
        if (App.GetProperty(name, Internal) is { } p) p.SetValue(null, value);
        else App.GetField(name, Internal)!.SetValue(null, value);
    }
    private static T ReadApp<T>(string name) => (T)(App.GetProperty(name, Internal)?.GetValue(null)
        ?? App.GetField(name, Internal)!.GetValue(null))!;

    private static void TestStability(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Environment.SetEnvironmentVariable("CHESSKIT_REMOTE_ENGINE_ENABLED", "false");
        using var overlay = new OverlayForm { Region = new Region(Rectangle.Empty) };
        _ = overlay.Handle;
        var box = new Rectangle(80, 80, 336, 336);
        SetApp("_lastTrackedBox", new Rect(box.X, box.Y, box.Width, box.Height));
        SetApp("_overlay", overlay);
        if (Array.IndexOf(args, "--queen") is int queen && queen >= 0)
            TestQueenBlock(args[queen + 1], args[2], args[3], overlay, box);
        TestHostFlashes(args[3], overlay, box);
        TestReleasePaint(args[2], overlay, box);
        TestImageDiff(overlay, box);
        TestOrientation(args[2]);
        SetApp("_overlay", null);
        SetApp("_currentFEN", "");
        SetApp("_continuousAnalysisEnabled", false);
        TestSnapshotRace();
        Console.WriteLine($"PASS {_checks} stability checks");
        if (!args.Contains("--race")) return;
        if (args.Contains("--history"))
        {
            try
            {
                Parallel.For(0, 6, worker =>
                {
                    for (int i = 0; i < 3000; ++i)
                    {
                        string key = $"4k3/8/8/8/8/8/8/4K3-{i % 20}";
                        if (worker == 0) InvokeApp("ResetConfirmedStateTimeline");
                        else if (worker < 3) InvokeApp("RememberConfirmedState", key);
                        else InvokeApp("FindRecentConfirmedState", key);
                    }
                });
                Console.WriteLine("PASS 18,000 concurrent history operations");
            }
            catch (AggregateException ex)
            {
                Console.WriteLine(ex.Flatten().InnerExceptions[0].GetBaseException());
                Environment.ExitCode = 1;
            }
        }
        var race = Task.Run(() => Parallel.For(0, 8, worker =>
        {
            for (int i = 0; i < 3000; ++i)
            {
                string key = $"4k3/8/8/8/8/8/8/4K3-{i % 1200}";
                InvokeApp("RememberManualOrientationOverride", key, true);
                InvokeApp("TryGetManualOrientationOverride", key, null);
                InvokeApp("RememberDismissedOrientationPrompt", key);
                if (worker % 2 == 0) InvokeApp("RemoveDismissedOrientationPrompt", key);
                else InvokeApp("IsOrientationPromptDismissed", key);
            }
        }));
        try
        {
            Check(race.Wait(15000), "Cache stress stalled");
            Check(ReadApp<LinkedList<string>>("_manualOrientationOverrideOrder").Count == 1000 &&
                ReadApp<Dictionary<string, bool>>("_manualOrientationOverrides").Count == 1000, "Manual cache overflow");
            Check(ReadApp<LinkedList<string>>("_dismissedOrientationPromptOrder").Count ==
                ReadApp<HashSet<string>>("_dismissedOrientationPrompts").Count, "Dismissal cache corrupted");
            Console.WriteLine("PASS 24,000 parallel cache cycles");
        }
        catch (Exception ex)
        {
            var error = ex is AggregateException aggregate ? aggregate.Flatten().InnerExceptions[0].GetBaseException() : ex;
            Console.WriteLine(error);
            Environment.ExitCode = 1;
        }
    }

    private static Bitmap DrawBoard(string fen, bool flip, int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        string cells = FenText.ExpandBoardPosition(fen.Split(' ')[0]);
        for (int i = 0; i < 64; ++i)
        {
            int k = flip ? 63 - i : i, r = k / 8, f = k % 8;
            var cell = Rectangle.FromLTRB(size * f / 8, size * r / 8, size * (f+1) / 8, size * (r+1) / 8);
            var light = flip ? Brushes.AliceBlue : Brushes.Cornsilk;
            var dark = flip ? Brushes.SlateGray : Brushes.DarkSeaGreen;
            g.FillRectangle((r + f) % 2 == 0 ? light : dark, cell);
            char c = cells[i];
            if (c == '.') continue;
            using var stream = typeof(OverlayForm).Assembly.GetManifestResourceStream(
                $"ChessKit.Assets.AnalysisBoardPieces.{(char.IsUpper(c) ? 'w' : 'b')}{char.ToUpperInvariant(c)}.png")!;
            using var piece = new Bitmap(stream);
            g.DrawImage(piece, cell);
        }
        return bitmap;
    }

    private static void TestQueenBlock(string file, string folder, string enginePath, OverlayForm overlay, Rectangle box)
    {
        const string before = "rnb1kb1r/pp1ppppp/2p2n2/2q1P3/8/8/PPPB1PPP/RN1QKB1R b KQkq - 0 1";
        string check = Predict(before, "c5e5")!;
        string block = Predict(check, "d1e2")!;
        Check(block.Split(' ')[0] == "rnb1kb1r/pp1ppppp/2p2n2/4q3/8/8/PPPBQPPP/RN2KB1R", "Wrong queen fixture");
        using var frame = OpenCvSharp.Cv2.ImRead(file);
        using var board = new OpenCvSharp.Mat(frame, new Rect(14, 21, 920, 920));
        SetApp("_externalBoardDetectedFlipped", true);
        SetApp("_externalOrientationLockedForCurrentGame", true);
        SetApp("_externalTrackedPositionCount", 11);
        SetApp("_analysisBothEnabled", true);
        SetApp("_inferredSideToMove", 'b');
        SetApp("_currentFEN", before);
        Check((bool)InvokeApp("CanFastConfirmLegalExternalFen", block, null)!, "Capture + block did not bridge");
        using var detector = new BoardVisionDetector();
        using var image = DrawBoard(before, true, 336);
        using var baseImage = BitmapConverter.ToMat(image);
        using var moved = DrawBoard(block, true, 336);
        using var finalImage = BitmapConverter.ToMat(moved);
        var combined = detector.EstimateBoardDiff(baseImage, finalImage);
        Check(combined.ChangedSquares == 4 && combined.ChangedSquareDetails.Count(s => s.LostPieceDetail) == 2,
            "Expected two vacated queen sources");
        InvokeApp("TryApplyOptimisticChangedSquaresFen", combined, finalImage);
        bool partial = ReadApp<string>("_currentFEN") != before;
        Console.WriteLine($"Fast prediction consumed part of a two-move capture = {partial}");
        Check(!partial, "One queen move consumed both moves");
        SetApp("_analysisBoardController", InvokeApp("CreateAnalysisBoardController"));
        foreach (bool flipped in new[] { true, false })
        foreach (var (position, move) in new[] {
            ("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", "e1g1"),
            ("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6"),
            (before, "c5e5"), (check, "d1e2") })
        {
            string next = Predict(position, move)!;
            using var oldVisual = DrawBoard(position, flipped, box.Width);
            using var newVisual = DrawBoard(next, flipped, box.Width);
            using var from = BitmapConverter.ToMat(oldVisual);
            using var to = BitmapConverter.ToMat(newVisual);
            var change = detector.EstimateBoardDiff(from, to);
            SetApp("_currentFEN", position);
            SetApp("_externalBoardDetectedFlipped", flipped);
            SetApp("_inferredSideToMove", position.Split(' ')[1][0]);
            bool fast = (bool)InvokeApp("TryApplyOptimisticChangedSquaresFen", change, to)!;
            Check(fast && ReadApp<string>("_currentFEN") == next &&
                ReadApp<char>("_inferredSideToMove") == next.Split(' ')[1][0], $"Failed single {move} flip={flipped}");
        }
        SetApp("_externalBoardDetectedFlipped", true);
        InvokeApp("ResetConfirmedBoardSnapshot");
        InvokeApp("ResetConfirmedStateTimeline");
        InvokeApp("ClearOptimisticCorrectionState");
        SetApp("_inferredSideToMove", 'w');
        SetApp("_currentFEN", check);
        Check((bool)InvokeApp("CanFastConfirmLegalExternalFen", block, null)!, "Reply not legal");
        string vision = block.Replace(" b ", " w ");
        SetApp("_currentFEN", vision);
        SetApp("_lastArrowSourceFEN", vision);
        SetApp("_currentMoveArrows", new List<MoveArrow> { new() { MovingSide = 'w', FromFile = 4, FromRank = 1, ToFile = 4, ToRank = 4 } });
        SetApp("_showingMoves", true);
        InvokeApp("RememberExternalArrowPerspectiveDisplay", vision, false);
        SetApp("_externalArrowPerspectiveFirstDisplayUtc", DateTime.UtcNow.AddSeconds(-2));
        SetApp("_continuousAnalysisEnabled", true);
        SetApp("_inferredSideToMove", 'b');
        Check(!(bool)InvokeApp("IsSameArrowSourcePosition", vision)! &&
            (bool)InvokeApp("GetRequestedAnalysisPerspective", vision, false)!, "White arrow lock overrode Black");
        SetApp("_inferredSideToMove", 'w');
        var oldResponse = ReadApp<int>("_analysisSessionVersion");
        InvokeApp("TryApplyStaticLastMoveHighlightTurnHint", vision, board);
        Check(ReadApp<char>("_inferredSideToMove") == 'w', "Single tint flipped turn");
        SetApp("_recentMouseInteractionUntilUtc", DateTime.UtcNow.AddSeconds(1));
        Thread.Sleep(110);
        InvokeApp("TryApplyStaticLastMoveHighlightTurnHint", vision, board);
        Check(ReadApp<char>("_inferredSideToMove") == 'w', "Mouse selection flipped turn");
        SetApp("_recentMouseInteractionUntilUtc", DateTime.MinValue);
        for (int i = 0; i < 4; i++)
        {
            InvokeApp("TryApplyStaticLastMoveHighlightTurnHint", vision, board);
            Thread.Sleep(100);
        }
        bool recovered = ReadApp<char>("_inferredSideToMove") == 'b' &&
            (bool)InvokeApp("GetRequestedAnalysisPerspective", vision, false)! &&
            !(bool)InvokeApp("IsAnalysisRequestStillCurrent", vision, false, oldResponse)!;
        Console.WriteLine($"Actual Qe2 screenshot: Black to move and stale White result rejected = {recovered}");
        using var host = new Form { Text = "ChessKit local queen replay", StartPosition = FormStartPosition.Manual,
            Bounds = box, FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, TopMost = true,
            BackgroundImage = moved };
        host.Show();
        Application.DoEvents();
        SetApp("_trackedHwnd", host.Handle);
        SetApp("_isTracking", true);
        SetApp("_maxArrowCount", 1);
        using var engine = new UCIEngine(enginePath);
        Check(Task.Run(engine.StartAsync).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() &&
            !engine.IsRemoteEngineActive, "Local Stockfish not ready");
        var result = Task.Run(() => engine.GetBestMoveAsync(block, 1200, 12, fixedDepthOnly: true))
            .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        int session = ReadApp<int>("_analysisSessionVersion");
        Check((bool)InvokeApp("ApplyAnalysisResult", result, vision, block, true, true, false,
            "refined", DateTime.UtcNow, session)!, "Refused valid Black result");
        Application.DoEvents();
        using var fresh = PaintOverlay(overlay, box);
        var reply = ReadApp<List<MoveArrow>>("_currentMoveArrows").Single();
        Check(Colored(fresh) > 0 && reply.MovingSide == 'b' && reply.IsFlipped, "Missing Black repaint");
        var late = Task.Run(() => engine.GetBestMoveAsync(vision, 1200, 12, fixedDepthOnly: true))
            .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        Check(!(bool)InvokeApp("ApplyAnalysisResult", late, vision, vision, false, true, false,
            "refined", DateTime.UtcNow, oldResponse)!, "Accepted stale White response");
        InvokeApp("RefreshDisplayedArrows");
        Application.DoEvents();
        using var held = PaintOverlay(overlay, box);
        Check(Colored(held) == Colored(fresh) && ReadApp<List<MoveArrow>>("_currentMoveArrows").Single().MovingSide == 'b',
            "Stale white paint won after correction");
        using var page = new Bitmap(1080, 399);
        using var g = Graphics.FromImage(page);
        using var attr = new ImageAttributes();
        attr.SetColorKey(Color.Magenta, Color.Magenta);
        attr.SetColorMatrix(new ColorMatrix { Matrix33 = (float)overlay.Opacity });
        g.Clear(Color.FromArgb(25, 28, 33));
        using var font = new Font("Segoe UI", 11);
        using var checkingVisual = DrawBoard(check, true, box.Width);
        foreach (var (x, label, background, paint) in new[] {
            (12, "After ...Qxe5+", checkingVisual, (Bitmap?)null),
            (372, "After Qe2   /   Black to move", moved, fresh),
            (732, "Late White result rejected", moved, held) })
        {
            g.DrawString(label, font, Brushes.White, x, 12);
            g.DrawImageUnscaled(background, x, 45);
            if (paint != null) g.DrawImage(paint, new Rectangle(x, 45, 336, 336), 0, 0, 336, 336, GraphicsUnit.Pixel, attr);
        }
        page.Save(Path.Combine(folder, "queen-replay.png"), ImageFormat.Png);
        host.Close();
        SetApp("_trackedHwnd", IntPtr.Zero);
        SetApp("_isTracking", false);
        SetApp("_awaitingRawBoardConfirmation", true);
        var settle = DateTime.UtcNow.AddMilliseconds(100);
        SetApp("_localReleaseSettleUntilUtc", settle);
        bool earlyRestore = (bool)InvokeApp("TryReleaseSameBoardHold", settle.AddMilliseconds(60), null)!;
        Console.WriteLine($"One delayed, unchanged result allowed repaint = {earlyRestore}");
        Check(recovered && !earlyRestore, "Wrong turn or premature recovery");
        Check(!(bool)InvokeApp("TryReleaseSameBoardHold", settle.AddMilliseconds(200), combined)!,
            "Model response overrode two empty source squares");
        Check(!(bool)InvokeApp("TryReleaseSameBoardHold", settle.AddMilliseconds(400), null)!,
            "Conflicting evidence did not reset same-board samples");
        InvokeApp("ResetConfirmedBoardSnapshot");
        SetApp("_continuousAnalysisEnabled", false);
        SetApp("_inferredSideToMove", 'w');
        InvokeApp("RememberConfirmedState", vision);
        SetApp("_currentFEN", check);
        InvokeApp("ApplyConfirmedFen", vision, board, true, "[REPLAY]", false, true);
        Check(ReadApp<string>("_currentFEN") == vision && ReadApp<char>("_inferredSideToMove") == 'b',
            "Stale history beat a legal queen block");
        SetApp("_currentFEN", before);
        SetApp("_inferredSideToMove", 'b');
        InvokeApp("ApplyConfirmedFen", vision, board, true, "[REPLAY]", false, true);
        Check(ReadApp<string>("_currentFEN") == vision && ReadApp<char>("_inferredSideToMove") == 'b',
            "Both plies not committed");
        InvokeApp("ResetTurnHintProbes", vision);
        SetApp("_inferredSideToMove", 'w');
        InvokeApp("TryApplyStaticLastMoveHighlightTurnHint", vision, board);
        Thread.Sleep(125);
        InvokeApp("TryApplyStaticLastMoveHighlightTurnHint", vision, board);
        Check(ReadApp<char>("_inferredSideToMove") == 'w', "Highlights overrode a verified turn");
        SetApp("_analysisBoardController", null);
        InvokeApp("ResetConfirmedStateTimeline");
        InvokeApp("ResetConfirmedBoardSnapshot");
        SetApp("_analysisBothEnabled", false);
        SetApp("_externalTrackedPositionCount", 0);
    }

    private static void TestHostFlashes(string enginePath, OverlayForm overlay, Rectangle box)
    {
        const string fen = "r1k3r1/p4pp1/1n2b3/7N/2p1P2P/5P2/PPP2BP1/R3K2R b KQ - 0 10";
        using var engine = new UCIEngine(enginePath) { MaxDepth = 12 };
        using var host = new Form { Bounds = box, StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, TopMost = true };
        host.Show();
        Application.DoEvents();
        SetApp("_stockfish", engine);
        SetApp("_trackedHwnd", host.Handle);
        SetApp("_isTracking", true);
        SetApp("_continuousAnalysisEnabled", true);
        SetApp("_externalOrientationLockedForCurrentGame", true);
        SetApp("_externalBoardDetectedFlipped", false);
        SetApp("_analysisBothEnabled", true);
        SetApp("_currentFEN", fen);
        SetApp("_inferredSideToMove", 'b');
        SetApp("_maxArrowCount", 1);
        var local = new Rectangle(box.X - SystemInformation.VirtualScreen.Left, box.Y - SystemInformation.VirtualScreen.Top,
            box.Width, box.Height);
        overlay.Region = new Region(local);
        int flashes = 0;
        foreach (var stage in new[] { "quick", "prefetch" })
        {
            InvokeApp("ResetConfirmedBoardSnapshot");
            InvokeApp("ClearDisplayedArrowsForPositionChange", false, null);
            int session = ReadApp<int>("_analysisSessionVersion");
            void Submit(string move, string pass, int depth)
            {
                var result = new BestMoveResult { Success = true, AnalysisFen = fen, BestMove = move,
                    AnalysisDepth = depth, Variations = [new MoveVariation { Depth = depth, Rank = 1, Moves = [move] }] };
                Check((bool)InvokeApp("ApplyAnalysisResult", result, fen, fen, true, false, false,
                    pass, DateTime.UtcNow, session)!, "Failed replay: " + pass);
            }
            Submit("c4c3", stage, stage == "quick" ? 6 : 11);
            Application.DoEvents();
            if (ReadApp<bool>("_showingMoves")) flashes++;
            Submit("b6a4", "refined", 12);
            Application.DoEvents();
            using var first = PaintOverlay(overlay, box);
            Thread.Sleep(45);
            Application.DoEvents();
            using var last = PaintOverlay(overlay, box);
            Check(Colored(first) > 0 && Colored(last) == Colored(first) &&
                ReadApp<List<MoveArrow>>("_currentMoveArrows").Single().FromFile == 1, "Late preview replaced refined arrow");
            InvokeApp("ClearDisplayedArrowsForPositionChange", false, null);
            Submit("c4c3", stage, stage == "quick" ? 6 : 11);
            Thread.Sleep(60);
            Application.DoEvents();
            Check(ReadApp<bool>("_showingMoves"), "Preview starved without refinement");
            bool painted = false;
            void DetectErase(object? sender, PaintEventArgs e) => painted |= e.ClipRectangle.IntersectsWith(local);
            overlay.Paint += DetectErase;
            InvokeApp("HideUntilBoardConfirmation", "local move release", 50);
            overlay.Paint -= DetectErase;
            using var empty = PaintOverlay(overlay, box);
            Check(painted && overlay.Visible && Colored(empty) == 0, "Surface was hidden without an empty paint");
            InvokeApp("ReleaseConfirmedBoardHold");
            session = ReadApp<int>("_analysisSessionVersion");
            InvokeApp("ClearDisplayedArrowsForPositionChange", false, null);
            Submit("c4c3", stage, stage == "quick" ? 6 : 11);
            InvokeApp("HideUntilBoardConfirmation", "local move release", 50);
            Thread.Sleep(50);
            Application.DoEvents();
            using var hidden = PaintOverlay(overlay, box);
            Check(!ReadApp<bool>("_showingMoves") && Colored(hidden) == 0, "Preview resurfaced after release");
        }
        Console.WriteLine($"Immediate transient preview paints: {flashes}/2");
        Check(flashes == 0, "Quick suggestions flashed before refinement");
        overlay.Region = new Region(Rectangle.Empty);
        InvokeApp("ResetConfirmedBoardSnapshot");
        SetApp("_stockfish", null);
        SetApp("_analysisBothEnabled", false);
        SetApp("_isTracking", false);
        SetApp("_currentFEN", "");
        SetApp("_trackedHwnd", IntPtr.Zero);
        SetApp("_externalOrientationLockedForCurrentGame", false);
    }

    private static void TestReleasePaint(string folder, OverlayForm overlay, Rectangle box)
    {
        using var sheet = new Bitmap(1440, 790);
        using var page = Graphics.FromImage(sheet);
        page.Clear(Color.FromArgb(25, 28, 33));
        using var font = new Font("Segoe UI", 11);
        using var attr = new ImageAttributes();
        attr.SetColorKey(Color.Magenta, Color.Magenta);
        attr.SetColorMatrix(new ColorMatrix { Matrix33 = (float)overlay.Opacity });
        SetApp("_continuousAnalysisEnabled", true);
        SetApp("_arrowDisplayGeneration", Math.Max(50, ReadApp<int>("_arrowDisplayGeneration")));
        using var host = new Form
        {
            Text = "ChessKit local release replay", FormBorderStyle = FormBorderStyle.None,
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Bounds = box, TopMost = true, BackColor = Color.FromArgb(25, 28, 33)
        };
        host.Show();
        Application.DoEvents();
        SetApp("_trackedHwnd", host.Handle);
        SetApp("_isTracking", true);
        SetApp("_externalOrientationLockedForCurrentGame", true);
        string black = Predict(Start, "e2e4")!;
        var times = new List<double>();
        int round = 0;
        foreach (var mode in new[] { MoveDisplayMode.Arrows, MoveDisplayMode.Pixels })
        foreach (var (fen, move, reply) in new[] {
            (Start, "e2e4", "e7e5"), (black, "e7e5", "g1f3"), (Start, "g1f3", "d7d5"),
            ("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", "e1g1", "e8c8"),
            ("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6", "e8d7"),
            ("4k3/8/8/3p4/4P3/8/8/4K3 b - - 0 1", "d5e4", "e1d2") })
        foreach (bool flip in new[] { false, true })
        foreach (bool twoClicks in new[] { false, true })
        {
            string next = Predict(fen, move)!;
            Check(next != null && Predict(next, reply) != null, "Invalid replay moves: " + move);
            int panel = mode == MoveDisplayMode.Arrows && move == "e2e4" && !flip && !twoClicks ? 0 :
                mode == MoveDisplayMode.Arrows && move == "e7e5" && flip && twoClicks ? 1 : -1;
            InvokeApp("ResetConfirmedBoardSnapshot");
            SetApp("_externalBoardDetectedFlipped", flip);
            SetApp("_currentFEN", fen);
            SetApp("_inferredSideToMove", fen.Split(' ')[1][0]);
            SetApp("_lastArrowSourceFEN", fen);
            SetApp("_showingMoves", true);
            int gen = ReadApp<int>("_arrowDisplayGeneration") + 1;
            SetApp("_arrowDisplayGeneration", gen);
            overlay.SetMoveDisplayMode(mode);
            MoveArrow Arrow(string uci, string position) => new() { FromFile = uci[0]-'a', FromRank = uci[1]-'1',
                ToFile = uci[2]-'a', ToRank = uci[3]-'1', MovingSide = position.Split(' ')[1][0], Depth = 12, Strength = 1, IsFlipped = flip };
            List<MoveArrow> old = [Arrow(move, fen)];
            SetApp("_currentMoveArrows", old);
            overlay.ShowMoveArrows(box, old, gen, 60000);
            void Frame(int column, string title, string position, bool visible)
            {
                Application.DoEvents();
                using var paint = PaintOverlay(overlay, box);
                Check((Colored(paint) > 0) == visible, $"Frame {title}: {mode} {move} flip={flip} clicks={twoClicks}");
                if (panel < 0 || column < 0) return;
                using var board = DrawBoard(position, flip, box.Width);
                var target = new Rectangle(12 + column * 360, 40 + panel * 395, box.Width, box.Height);
                page.DrawString(title, font, Brushes.White, target.X, target.Y - 31);
                page.DrawImageUnscaled(board, target.Location);
                page.DrawImage(paint, target, 0, 0, box.Width, box.Height, GraphicsUnit.Pixel, attr);
            }
            Point Square(int k)
            {
                int f = move[k] - 'a', r = move[k+1] - '1';
                return new(box.Left + ((flip ? 7-f : f)*2+1)*box.Width/16,
                    box.Top + ((flip ? r : 7-r)*2+1)*box.Height/16);
            }
            void Pointer(bool down, Point where, bool right = false) => InvokeApp("ObserveBoardPointer", down, right, where);
            Point src = Square(0), dst = Square(2);
            Pointer(true, Point.Empty);
            Pointer(true, src);
            Pointer(false, dst);
            Frame(-1, "Drag from outside", fen, true);
            Pointer(true, src);
            Pointer(false, Point.Empty);
            Pointer(false, src, true);
            Pointer(true, src);
            Pointer(false, src);
            Pointer(true, src);
            Pointer(false, src);
            Frame(-1, "Cancelled and right clicks", fen, true);
            Pointer(true, src);
            if (twoClicks) { Pointer(false, src); Pointer(true, dst); }
            Frame(0, (twoClicks ? "Two clicks" : "Drag") + "   /   " + move, fen, true);
            var watch = Stopwatch.StartNew();
            Pointer(false, dst);
            Application.DoEvents();
            times.Add(watch.Elapsed.TotalMilliseconds);
            Frame(1, "Release", next!, false);
            Check(ReadApp<bool>("_awaitingRawBoardConfirmation") && ReadApp<string>("_currentFEN") == fen,
                "Release must not commit a board");
            for (int i = 0; i < 4; i++)
            {
                overlay.ShowMoveArrows(box, old, gen, 60000);
                InvokeApp("RefreshDisplayedArrows");
                Frame(i == 3 ? 2 : -1, "Late old result", next!, false);
            }
            var until = ReadApp<DateTime>("_localReleaseSettleUntilUtc");
            Check(!(bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(-1), null)! &&
                ReadApp<bool>("_awaitingRawBoardConfirmation"), "Stale pre-animation frame released hold");
            Check(!(bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(1), null)!,
                "Single unchanged observation restored arrows");
            Check(!(bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(25), null)!,
                "Closely spaced frames restored arrows");
            Frame(-1, "Late unchanged result", fen, false);
            Check(!(bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(360), null)!,
                "Restored arrows in the host's 687 ms retry window");
            if (twoClicks)
            {
                Pointer(true, src);
                Pointer(false, src);
                Pointer(true, dst);
                Pointer(false, dst);
                Check(ReadApp<DateTime>("_unchangedReleaseFrameUtc") == DateTime.MinValue,
                    "Second release retained evidence from first release");
                until = ReadApp<DateTime>("_localReleaseSettleUntilUtc");
                Check(!(bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(50), null)!,
                    "Restored arrows on retry");
            }
            Check((bool)InvokeApp("TryReleaseSameBoardHold", until.AddMilliseconds(800), null)! &&
                !ReadApp<bool>("_awaitingRawBoardConfirmation"), "Rejected move kept hold");
            SetApp("_lastArrowSourceFEN", fen);
            SetApp("_currentMoveArrows", old);
            InvokeApp("RefreshDisplayedArrows");
            Frame(-1, "Rejected move", fen, true);
            SetApp("_currentFEN", next);
            int latest = ReadApp<int>("_arrowDisplayGeneration") + 1;
            SetApp("_arrowDisplayGeneration", latest);
            overlay.ShowMoveArrows(box, [Arrow(reply, next!)], latest, 60000);
            overlay.HideArrows(gen, false);
            Frame(3, "Reply   /   " + reply, next!, true);
            round++;
        }
        times.Sort();
        Console.WriteLine($"{round} releases, dispatch+UI drain median {times[round/2]:F2}ms, max {times[^1]:F2}ms");
        sheet.Save(Path.Combine(folder, "stability-arrows.png"), ImageFormat.Png);
        SetApp("_externalOrientationLockedForCurrentGame", false);
        SetApp("_trackedHwnd", IntPtr.Zero);
        SetApp("_currentFEN", "");
        SetApp("_currentMoveArrows", null);
        SetApp("_lastArrowSourceFEN", "");
        SetApp("_showingMoves", false);
    }

    private static void TestImageDiff(OverlayForm overlay, Rectangle box)
    {
        using var detector = new BoardVisionDetector();
        overlay.SetMoveDisplayMode(MoveDisplayMode.Arrows);
        int cleared = 0, total = 0;
        var afterWhite = Predict(Start, "e2e4")!;
        foreach (bool flip in new[] { false, true })
        foreach (var (position, move) in new[] { (Start,"e2e4"),(Start,"b1c3"),(afterWhite,"e7e5"),(afterWhite,"g8f6") })
        {
            using var board = DrawBoard(position, flip, box.Width);
            using var before = BitmapConverter.ToMat(board);
            using var afterBoard = DrawBoard(Predict(position, move)!, flip, box.Width);
            using var after = BitmapConverter.ToMat(afterBoard);
            using var tintedBoard = new Bitmap(board);
            using (var g = Graphics.FromImage(tintedBoard))
            using (var brush = new SolidBrush(Color.FromArgb(110, 40, 100, 25)))
            {
                for (int k = 0; k < 4; k += 2)
                {
                    int f = move[k] - 'a', r = move[k+1] - '1';
                    g.FillRectangle(brush, (flip ? 7-f : f)*42, (flip ? r : 7-r)*42, 42, 42);
                }
            }
            using var tinted = BitmapConverter.ToMat(tintedBoard);
            var selection = detector.EstimateBoardDiff(before, tinted);
            var diff = detector.EstimateBoardDiff(before, after);
            InvokeApp("ResetConfirmedBoardSnapshot");
            SetApp("_externalBoardDetectedFlipped", flip);
            SetApp("_currentFEN", position);
            SetApp("_inferredSideToMove", position.Split(' ')[1][0]);
            SetApp("_showingMoves", true);
            int gen = ReadApp<int>("_arrowDisplayGeneration") + 1;
            SetApp("_arrowDisplayGeneration", gen);
            List<MoveArrow> arrows = [new() { FromFile = move[0]-'a', FromRank = move[1]-'1', ToFile = move[2]-'a',
                ToRank = move[3]-'1', MovingSide = position.Split(' ')[1][0], Strength = 1, IsFlipped = flip }];
            overlay.ShowMoveArrows(box, arrows, gen, 60000);
            Check(selection.ChangedSquares >= 2 && !(bool)InvokeApp("HasVacatedMoveSource", selection)!,
                "Selection inferred as a move: " + move);
            InvokeApp("ClearStaleExternalArrowsOnRawBoardChange", selection);
            // A 229-267 ms same-position reply can outlive the 120 ms raw hide fuse.
            var sample = DateTime.UtcNow.AddMilliseconds(-230);
            SetApp("_lastConfirmedFenAtUtc", sample.AddSeconds(-1));
            SetApp("_pendingRawHideSinceUtc", sample);
            SetApp("_externalRawBoardChangeSettleUntilUtc", sample.AddMilliseconds(1));
            InvokeApp("TryReleaseSameBoardHold", sample, selection);
            InvokeApp("CheckPendingRawHideFuse");
            Application.DoEvents();
            using var selected = PaintOverlay(overlay, box);
            Check(Colored(selected) > 0, "Hidden on mere selection");
            SetApp("_pendingRawHideSinceUtc", sample);
            InvokeApp("CheckPendingRawHideFuse");
            Check(ReadApp<bool>("_awaitingRawBoardConfirmation"), "Unresolved change no longer hides");
            InvokeApp("ReleaseConfirmedBoardHold");
            SetApp("_showingMoves", true);
            gen = ReadApp<int>("_arrowDisplayGeneration") + 1;
            SetApp("_arrowDisplayGeneration", gen);
            overlay.ShowMoveArrows(box, arrows, gen, 60000);
            InvokeApp("ClearStaleExternalArrowsOnRawBoardChange", diff);
            Application.DoEvents();
            using var fresh = PaintOverlay(overlay, box);
            total++;
            if (Colored(fresh) == 0) cleared++;
            else Console.WriteLine($"Fallback: {move} flip={flip} changed={diff.ChangedSquares}");
        }
        Console.WriteLine($"Image-only first-frame clears: {cleared}/{total}");
        Check(cleared == total, "Image-only hide missed");
        InvokeApp("ResetConfirmedBoardSnapshot");
        SetApp("_currentFEN", "");
    }

    private static void TestSnapshotRace()
    {
        using var detector = new BoardVisionDetector();
        SetApp("_detector", detector);
        using var mat = new OpenCvSharp.Mat(288, 288, OpenCvSharp.MatType.CV_8UC3, OpenCvSharp.Scalar.All(111));
        Parallel.For(0, 4, thread =>
        {
            for (int i = 0; i < 500; ++i)
            {
                if (thread == 0) InvokeApp("ResetConfirmedBoardSnapshot");
                else if (thread == 1) InvokeApp("UpdateConfirmedBoardSnapshot", mat);
                else if (InvokeApp("CompareConfirmedBoardSnapshot", mat) is BoardVisionDetector.BoardDiffInfo diff &&
                    diff.ChangedSquares != 0) throw new Exception("Invalid baseline during concurrent read");
            }
        });
        InvokeApp("UpdateConfirmedBoardSnapshot", mat);
        Check(InvokeApp("CompareConfirmedBoardSnapshot", mat) is BoardVisionDetector.BoardDiffInfo { ChangedSquares: 0 },
            "Concurrent capture stress failed");
        InvokeApp("ResetConfirmedBoardSnapshot");
        SetApp("_detector", null);
        Console.WriteLine("2,000 concurrent snapshot operations");
    }

    private static void TestOrientation(string folder)
    {
        SetApp("_continuousAnalysisEnabled", true);
        SetApp("_analysisBothEnabled", true);
        SetApp("_overlay", null);
        SetApp("_trackedHwnd", new IntPtr(123));
        SetApp("_externalOrientationLockedForCurrentGame", false);
        SetApp("_externalBoardDetectedFlipped", false);
        static string Rotate(string fen) => (string)InvokeApp("Rotate180", fen)!;
        static (string Fen, bool? Flip, bool Strong) Resolve(string raw)
        {
            object?[] parameters = [raw, null, null];
            string result = (string)InvokeApp("NormalizeExternalDetectedFen", parameters)!;
            return (result, (bool?)parameters[1], (bool)parameters[2]!);
        }
        static string Row(int file, char pawn) =>
            (file == 0 ? "" : file.ToString()) + pawn + (file == 7 ? "" : (7-file).ToString());
        static string Placement(int file, int row, int other, int otherRow)
        {
            string[] ranks = ["4k3","8","8","8","8","8","8","4K3"];
            ranks[row] = Row(file, 'p');
            ranks[otherRow] = Row(other, 'P');
            return string.Join("/", ranks) + " w - - 0 1";
        }
        using var sheet = new Bitmap(1250, 1480);
        using var page = Graphics.FromImage(sheet);
        page.Clear(Color.FromArgb(25, 28, 33));
        using var font = new Font("Segoe UI", 10);
        int panel = 0;
        void Panel(string fen, bool flipped, string title)
        {
            int x = 10 + panel % 5 * 250, y = 8 + panel / 5 * 290;
            page.DrawString(title, font, Brushes.White, x, y);
            using var board = DrawBoard(fen, flipped, 230);
            page.DrawImageUnscaled(board, x, y+28);
            panel++;
        }
        int cases = 0;
        foreach (bool flip in new[] { false, true })
        {
            void Expect(string fen, string? caption = null)
            {
                var result = Resolve(flip ? Rotate(fen) : fen);
                Check(result.Flip == flip && result.Fen == fen && !ReadApp<bool>("_orientationPromptVisible"),
                    $"Incorrect orientation {fen} flip={flip} result={result}");
                if (caption != null) Panel(fen, flip, caption + (flip ? " / Black below" : " / White below"));
                cases++;
            }
            for (int file = 0; file < 8; file++)
            for (int a = 1; a < 6; ++a)
            for (int b = a + 1; b <= 6; ++b)
                Expect(Placement(file, a, file, b), file == 3 && a == 3 && b == 4 ? "Facing pair" : null);
            for (int file = 0; file < 8; ++file)
            for (int other = 0; other < 8; ++other)
                if (file != other) Expect(Placement(file, 1, other, 6), file == 0 && other == 6 ? "Home ranks" : null);
            Expect("4k3/P7/8/3p4/3P4/8/p7/4K3 w - - 0 1", "Mixed files");
            Expect("8/8/2K5/3p4/4P3/5k2/8/8 w - - 0 1", "Both kings / wrong way");
            Expect("r7/8/8/8/2P5/3k4/8/K7 w - - 0 1");
            Expect(Start, "Initial");
            string pawnless = "4k3/8/3r4/8/3N4/8/1R6/4K3 w - - 0 1";
            var decision = Resolve(flip ? Rotate(pawnless) : pawnless);
            Check(decision.Flip.HasValue && !ReadApp<bool>("_orientationPromptVisible"), "Prompt for pawnless ending");
            Panel(pawnless, flip, "No pawns / no question");
        }
        foreach (string bad in new[] { "4k3/8/8/8/8/8/8/8", "4k3/8/8/8/8/8/8/4K2P",
                     "4k3/8/8/8/8/8/8P/4K3", "4k3/8/8/8/8/8/8/3KK3" })
            Check(Resolve(bad).Flip == null && !ReadApp<bool>("_orientationPromptVisible"), "Prompt for invalid frame");
        Console.WriteLine($"{cases} facing, separated, mixed and initial positions");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        using var host = new OrientationPromptHost();
        SetApp("_orientationPromptHost", host);
        var prompt = (Form)typeof(OrientationPromptHost).GetField("_form", instance)!.GetValue(host)!;
        Check(prompt.IsHandleCreated, "Prompt host did not initialize");
        prompt.Invoke(() => prompt.Region = new Region(Rectangle.Empty));
        using var answered = new ManualResetEventSlim();
        host.DirectionChosen += up => { InvokeApp("OnOrientationPromptDirectionChosen", up); answered.Set(); };
        host.Dismissed += () => { InvokeApp("OnOrientationPromptDismissed"); answered.Set(); };
        foreach (bool flip in new[] { false, true })
        {
            string start = flip ? "8/5k2/8/3P4/8/8/1K6/8 b - - 0 1" : "8/6k1/8/2P5/8/8/1K6/8 b - - 0 1";
            string raw = flip ? Rotate(start) : start;
            string one = Predict(start, flip ? "f7f6" : "g7g6")!;
            string two = Predict(one, flip ? "d5d6" : "c5c6")!;
            string three = Predict(two, flip ? "f6g6" : "g6h6")!;
            Check(three != null, "Invalid continuation setup");
            SetApp("_trackedHwnd", new IntPtr(flip ? 222 : 111));
            InvokeApp("ResetExternalBoardAnalysisForBoardSwitch", "fresh puzzle");
            Check(Resolve(raw).Flip == null && !ReadApp<bool>("_orientationPromptVisible"), "Skipped grace");
            SetApp("_orientationCoordGraceUntilUtc", DateTime.MinValue);
            Check(Resolve(raw).Flip == null && ReadApp<bool>("_orientationPromptVisible"), "Lost ambiguous prompt");
            Panel(start, flip, flip ? "Choose down" : "Choose up");
            answered.Reset();
            prompt.Invoke(() =>
            {
                Check(prompt.Visible, "Requested prompt did not show");
                using var capture = new Bitmap(prompt.Width, prompt.Height);
                prompt.DrawToBitmap(capture, prompt.ClientRectangle);
                capture.Save(Path.Combine(folder, $"stability-prompt-{flip}.png"), ImageFormat.Png);
                prompt.Controls.OfType<Button>().Single(b => b.Text == (flip ? "Move Down" : "Move Up")).PerformClick();
            });
            Check(answered.Wait(2000) && !ReadApp<bool>("_orientationPromptVisible"), "Prompt did not close");
            prompt.Invoke(() => Check(!prompt.Visible, "Prompt reappeared"));
            foreach (var (position, label) in new[] { (start, "Return / same"), (one, "Return / one ply"), (two, "Return / two plies") })
            {
                InvokeApp("HideOverlaysAfterWindowGone", "minimize replay");
                InvokeApp("ResetExternalBoardAnalysisForBoardSwitch", "reacquired");
                SetApp("_trackedHwnd", new IntPtr(flip ? 222 : 111));
                InvokeApp("ShowOverlaysForTrackedWindow");
                SetApp("_lastTrackedBox", new Rect(430, 80, 501, 501));
                var result = Resolve(flip ? Rotate(position) : position);
                Check(result.Strong && result.Flip == flip && result.Fen == position &&
                    !ReadApp<bool>("_orientationPromptVisible"), $"Forgot orientation {label}: {result}");
                Panel(position, flip, label);
            }
            InvokeApp("RememberExternalOrientation", two, flip);
            string moved = flip ? Rotate(three!) : three!;
            Check(Resolve(moved).Flip == flip, "Did not advance orientation anchor");
            Panel(three!, flip, "Continue after restore");
            SetApp("_trackedHwnd", new IntPtr(991));
            Check(Resolve(moved).Flip == null, "Other window inherited orientation");
            SetApp("_gridWindow", new IntPtr(991));
            var tiles = new Rect[] { new(10, 10, 305, 305), new(352, 10, 305, 305) };
            SetApp("_gridBoards", tiles);
            SetApp("_boardOffsetInWindow", tiles[0]);
            InvokeApp("RememberExternalOrientation", two, flip);
            SetApp("_boardOffsetInWindow", tiles[1]);
            Check(Resolve(moved).Flip == null, "Neighboring tile inherited orientation");
            SetApp("_boardOffsetInWindow", tiles[0]);
            Check(Resolve(moved).Flip == flip, "Lost orientation for original grid tile");
            Check(Resolve("8/8/7k/8/7P/8/5K2/8 w - - 0 1").Flip == null, "Unrelated puzzle inherited direction");
            SetApp("_gridWindow", IntPtr.Zero);
        }
        const string blackOnly = "8/2k5/8/8/5p2/8/6K1/8 w - - 0 1";
        SetApp("_trackedHwnd", new IntPtr(9999));
        InvokeApp("ResetExternalBoardAnalysisForBoardSwitch", "black pawn puzzle");
        Resolve(blackOnly);
        SetApp("_orientationCoordGraceUntilUtc", DateTime.MinValue);
        answered.Reset();
        Resolve(blackOnly);
        prompt.Invoke(() =>
        {
            Check(prompt.Visible && prompt.Controls.OfType<Label>().Any(l => l.Text.Contains("black pawns")), "Wrong reference pawn");
            prompt.Controls.OfType<Button>().Single(b => b.Text == "Not now").PerformClick();
        });
        Check(answered.Wait(2000), "Dismiss timed out");
        Resolve(blackOnly);
        Check(!ReadApp<bool>("_orientationPromptVisible"), "Dismissed prompt reappeared");
        for (int i = 0; i < 80; ++i)
        {
            Check(host.TryShowPrompt('w', null), "Could not queue prompt");
            host.Hide();
        }
        prompt.Invoke(() => Check(!prompt.Visible, "Queued stale prompt resurfaced"));
        var uiThread = (Thread)typeof(OrientationPromptHost).GetField("_thread", instance)!.GetValue(host)!;
        host.TryShowPrompt('b', null);
        host.Dispose();
        Check(uiThread.Join(3000) && !host.TryShowPrompt('w', null), "Prompt thread survived disposal");
        SetApp("_orientationPromptHost", null);
        sheet.Save(Path.Combine(folder, "stability-positions.png"), ImageFormat.Png);
    }
}
