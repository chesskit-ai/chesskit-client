using ChessKit;
using System.Diagnostics;
using System.Drawing.Imaging;
using OpenCvSharp.Extensions;
using Rect = OpenCvSharp.Rect;

internal static partial class Program
{
    // Same 13 moves and first-response delays as the host trace. Rendered frames
    // and a fixed reply stand in for the unavailable desktop video and engine.
    private static void TestReleaseResample(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Environment.SetEnvironmentVariable("CHESSKIT_REMOTE_ENGINE_ENABLED", "false");
        var box = new Rectangle(70, 70, 336, 336);
        using var overlay = new OverlayForm();
        var region = new Rectangle(box.Left - SystemInformation.VirtualScreen.Left,
            box.Top - SystemInformation.VirtualScreen.Top, box.Width, box.Height);
        overlay.Region = new Region(region);
        _ = overlay.Handle;
        using var host = new Form { Bounds = box, StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.None, TopMost = true };
        host.Show();
        Application.DoEvents();
        using var detector = new BoardVisionDetector();
        using var engine = new UCIEngine(args[2]) { MaxDepth = 12 };
        SetApp("_overlay", overlay);
        SetApp("_detector", detector);
        SetApp("_trackedHwnd", host.Handle);
        SetApp("_isTracking", true);
        SetApp("_analysisBothEnabled", true);
        SetApp("_analysisBoardController", InvokeApp("CreateAnalysisBoardController"));
        SetApp("_maxArrowCount", 1);
        SetApp("_lastTrackedBox", new Rect(box.X, box.Y, box.Width, box.Height));
        var samples = new List<(double Confirm, double Paint, int Requests)>();
        int paints = 0, erases = 0, hiddenSamples = 0;
        overlay.Paint += (_,e) =>
        {
            if (!e.ClipRectangle.IntersectsWith(region)) return;
            if (ReadApp<bool>("_awaitingRawBoardConfirmation")) erases++;
            else paints++;
        };
        var turns = new (string move, string reply, int wait)[] {
            ("c5d4","c2c3",220), ("d4c3","b1c3",221), ("e7e6","g1f3",220),
            ("b8c6","f1c4",221), ("a7a6","e1g1",220), ("b7b5","c4b3",228),
            ("c6a5","a2a3",220), ("a5b3","d1b3",220), ("c8b7","c1e3",217),
            ("f8c5","b3d1",219), ("d8b6","d1d3",219), ("c5e3","f2e3",218),
            ("g8f6","e4e5",230) };
        using var sheet = new Bitmap(1440, 790);
        using var page = Graphics.FromImage(sheet);
        page.Clear(Color.FromArgb(25, 28, 33));
        using var font = new Font("Segoe UI", 11);
        using var attr = new ImageAttributes();
        attr.SetColorKey(Color.Magenta, Color.Magenta);
        attr.SetColorMatrix(new ColorMatrix { Matrix33 = 0.3f });
        InvokeApp("EnableHighResolutionTimer");
        try
        {
            if (args.Contains("--guard-tests")) TestIncompleteDrops(overlay, box);
            for (int pass = -1; pass < 2; pass++)
            {
                bool flipped = pass != 1;
                string fen = Start;
                foreach (string uci in new[] { "e2e4","c7c5","d2d4" }) fen = Predict(fen, uci)!;
                foreach (var (move, reply, wait) in turns)
                {
                    if (pass < 0 && move != "c5d4") break;
                    string next = Predict(fen, move) ?? throw new Exception("Invalid fixture: " + move);
                    string after = Predict(next, reply) ?? throw new Exception("Invalid reply " + reply + " for " + next);
                    using var original = DrawBoard(fen, flipped, box.Width);
                    using var final = DrawBoard(next, flipped, box.Width);
                    using var drop = new Bitmap(original);
                    Point Square(int k)
                    {
                        int f = move[k] - 'a', r = move[k+1] - '1';
                        return new((flipped ? 7-f : f)*42 + 21, (flipped ? r : 7-r)*42 + 21);
                    }
                    Point src = Square(0), dst = Square(2);
                    using (var g = Graphics.FromImage(drop))
                    using (var brush = new SolidBrush(Color.FromArgb(120, 35, 95, 10)))
                        g.FillRectangle(brush, src.X - 21, src.Y - 21, 42, 42);
                    using var oldMat = BitmapConverter.ToMat(original);
                    using var partial = BitmapConverter.ToMat(drop);
                    using var newMat = BitmapConverter.ToMat(final);
                    InvokeApp("ResetConfirmedStateTimeline");
                    InvokeApp("ResetConfirmedBoardSnapshot");
                    SetApp("_currentFEN",fen);
                    SetApp("_inferredSideToMove",'b');
                    SetApp("_externalOrientationLockedForCurrentGame",true);
                    SetApp("_externalBoardDetectedFlipped",flipped);
                    SetApp("_continuousAnalysisEnabled",true);
                    SetApp("_rapidPostOptimisticMoveHoldUntilUtc",DateTime.MinValue);
                    SetApp("_lastArrowSourceFEN",fen);
                    SetApp("_showingMoves",true);
                    InvokeApp("UpdateConfirmedBoardSnapshot",oldMat);
                    var gen = ReadApp<int>("_arrowDisplayGeneration")+1;
                    SetApp("_arrowDisplayGeneration",gen);
                    List<MoveArrow> arrows = [new() { FromFile = move[0]-'a', FromRank = move[1]-'1',
                        ToFile = move[2]-'a', ToRank = move[3]-'1', Strength = 1, MovingSide = 'b', IsFlipped = flipped }];
                    SetApp("_currentMoveArrows",arrows);
                    host.BackgroundImage = original;
                    overlay.ShowMoveArrows(box, arrows, gen, 60000);
                    Application.DoEvents();
                    void Panel(int col, string title, Bitmap board)
                    {
                        if (pass < 0 || move != (flipped ? "c5d4" : "g8f6")) return;
                        var pos = new Rectangle(12 + col*360, 40 + pass*395, box.Width, box.Height);
                        using var paint = PaintOverlay(overlay,box);
                        page.DrawString(title,font,Brushes.White,pos.X,pos.Y-30);
                        page.DrawImageUnscaled(board,pos.Location);
                        page.DrawImage(paint,pos,0,0,box.Width,box.Height,GraphicsUnit.Pixel,attr);
                    }
                    Panel(0,"Before " + move, original);
                    void Press(bool down, Point where) =>
                        InvokeApp("ObserveBoardPointer",down,false,new Point(box.X+where.X,box.Y+where.Y));
                    Press(true,src);
                    InvokeApp("UpdateFenMousePause",true);
                    if (pass==1)
                    {
                        Press(false,src);
                        InvokeApp("UpdateFenMousePause",false);
                        Press(true,dst);
                        InvokeApp("UpdateFenMousePause",true);
                    }
                    int clears = erases;
                    var sw = Stopwatch.StartNew();
                    Press(false,dst);
                    Check(ReadApp<bool>("_awaitingRawBoardConfirmation") && erases>clears, "Missing release clear " + move);
                    int requests = 0;
                    bool moved = false;
                    int seen = paints;
                    while (sw.ElapsedMilliseconds < 1000)
                    {
                        double frame = sw.Elapsed.TotalMilliseconds;
                        bool pause = (bool)InvokeApp("UpdateFenMousePause",false)!;
                        if (!pause)
                        {
                            var view = frame < 24 ? partial : newMat;
                            var diff = (BoardVisionDetector.BoardDiffInfo)InvokeApp("CompareConfirmedBoardSnapshot",view)!;
                            InvokeApp("ClearStaleExternalArrowsOnRawBoardChange",diff);
                            // The test supplies a recorded-style cache hit rather than scheduling an engine.
                            SetApp("_isTracking",false);
                            moved = (bool)InvokeApp("TryApplyOptimisticChangedSquaresFen",diff,view)!;
                            SetApp("_isTracking",true);
                            if (moved) break;
                            if (view==newMat) throw new Exception("Local confirmation failed: "+move+" diff="+diff.ChangedSquares);
                            requests++;
                            var capture = DateTime.UtcNow;
                            while (sw.Elapsed.TotalMilliseconds < frame+wait) { Application.DoEvents(); Thread.Sleep(1); }
                            Check(!(bool)InvokeApp("TryReleaseSameBoardHold",capture,diff)!, "Premature recovery");
                        }
                        overlay.ShowMoveArrows(box,arrows,gen,60000);
                        InvokeApp("RefreshDisplayedArrows");
                        Application.DoEvents();
                        using var hidden = PaintOverlay(overlay,box);
                        Check(Colored(hidden)==0 && paints==seen, "Old arrows returned: "+move);
                        hiddenSamples++;
                        if (frame<6) Panel(1,"Release",drop);
                        while (sw.Elapsed.TotalMilliseconds < frame+16) { Application.DoEvents(); Thread.Sleep(1); }
                    }
                    var confirmed = sw.Elapsed.TotalMilliseconds;
                    Check(moved && ReadApp<string>("_currentFEN").Split(' ')[0]==next.Split(' ')[0] &&
                        ReadApp<char>("_inferredSideToMove")=='w', "Incorrect confirmation: "+move);
                    var confirmedFen = ReadApp<string>("_currentFEN");
                    host.BackgroundImage = final;
                    SetApp("_stockfish",engine);
                    var prediction = new BestMoveResult { Success=true, BestMove=reply, AnalysisFen=confirmedFen,
                        AnalysisDepth=11, Variations=[new MoveVariation { Depth=11, Rank=1, Moves=[reply] }] };
                    Check((bool)InvokeApp("ApplyAnalysisResult",prediction,confirmedFen,confirmedFen,false,
                        flipped,false,"prefetch",DateTime.UtcNow,ReadApp<int>("_analysisSessionVersion"))!, "Cache replay failed");
                    overlay.ShowMoveArrows(box,arrows,gen,60000);
                    Application.DoEvents();
                    Panel(2,"Late old result",final);
                    while (!ReadApp<bool>("_showingMoves") && sw.ElapsedMilliseconds<1200)
                    { Application.DoEvents(); Thread.Sleep(1); }
                    overlay.Update();
                    var painted = sw.Elapsed.TotalMilliseconds;
                    using var fresh = PaintOverlay(overlay,box);
                    Check(Colored(fresh)>0 && ReadApp<List<MoveArrow>>("_currentMoveArrows").Single().MovingSide=='w',
                        "Missing reply: "+move);
                    Panel(3,"Next side / "+reply,final);
                    if (pass>=0) samples.Add((confirmed,painted,requests));
                    host.BackgroundImage = null;
                    SetApp("_stockfish",null);
                    fen=after;
                }
            }
        }
        finally { InvokeApp("DisableHighResolutionTimer"); }
        double Median(IEnumerable<double> values) => values.Order().Skip(samples.Count/2).First();
        Console.WriteLine($"n={samples.Count}, simulated vision calls={samples.Sum(x=>x.Requests)}, release to confirm p50={Median(samples.Select(x=>x.Confirm)):F1}ms, release to paint p50={Median(samples.Select(x=>x.Paint)):F1}ms, p95={samples.Select(x=>x.Paint).Order().ElementAt((int)Math.Ceiling(samples.Count*.95)-1):F1}ms");
        Console.WriteLine($"PASS: {_checks} checks, {hiddenSamples} hidden frames, {erases} clear paints");
        sheet.Save(args[1],ImageFormat.Png);
    }

    private static void TestIncompleteDrops(OverlayForm overlay, Rectangle box)
    {
        int rejected = 0;
        foreach (bool flip in new[] { false, true })
        foreach (var (position, move, other) in new[] {
            (Start, "e2e4", "e2e3"),
            ("4k3/8/8/3p4/4P3/8/8/4K3 b - - 0 1", "d5e4", "d5d4") })
        {
            Point At(int k)
            {
                int f = move[k]-'a', r = move[k+1]-'1';
                return new Point((flip ? 7-f : f)*42 + 21, (flip ? r : 7-r)*42 + 21);
            }
            var src = At(0);
            var dst = At(2);
            using var board = DrawBoard(position, flip, box.Width);
            using var before = BitmapConverter.ToMat(board);
            using var moved = DrawBoard(Predict(position, move)!, flip, box.Width);
            using var alternative = DrawBoard(Predict(position, other)!, flip, box.Width);
            using var tint = new Bitmap(board);
            using var lifted = new Bitmap(board);
            using (var g = Graphics.FromImage(tint))
            using (var brush = new SolidBrush(Color.FromArgb(110, 30, 80, 5)))
            {
                g.FillRectangle(brush, src.X-21, src.Y-21, 42,42);
                g.FillRectangle(brush, dst.X-21, dst.Y-21, 42,42);
            }
            using (var g = Graphics.FromImage(lifted))
            using (var brush = new SolidBrush(Color.FromArgb(100, 30, 80, 5)))
            {
                var cell = new Rectangle(src.X-21,src.Y-21,42,42);
                g.DrawImage(moved, cell, cell, GraphicsUnit.Pixel);
                g.FillRectangle(brush, dst.X-21,dst.Y-21,42,42);
            }
            InvokeApp("ResetConfirmedBoardSnapshot");
            InvokeApp("ResetPendingFenCandidate");
            SetApp("_externalOrientationLockedForCurrentGame",true);
            SetApp("_externalBoardDetectedFlipped",flip);
            SetApp("_currentFEN",position);
            SetApp("_inferredSideToMove",position.Split(' ')[1][0]);
            SetApp("_continuousAnalysisEnabled",true);
            SetApp("_showingMoves",true);
            SetApp("_rapidPostOptimisticMoveHoldUntilUtc",DateTime.MinValue);
            InvokeApp("UpdateConfirmedBoardSnapshot",before);
            void Press(bool down, Point where)
                => InvokeApp("ObserveBoardPointer",down,false,new Point(box.X+where.X,box.Y+where.Y));
            Press(true,src);
            InvokeApp("UpdateFenMousePause",true);
            Press(false,dst);
            Check((bool)InvokeApp("UpdateFenMousePause",false)!, "Release was not gated");
            Thread.Sleep(45);
            Check(!(bool)InvokeApp("UpdateFenMousePause",false)!, "Release kept waiting");
            foreach (var frame in new[] { board, tint, lifted, alternative })
            {
                using var view = BitmapConverter.ToMat(frame);
                var diff = (BoardVisionDetector.BoardDiffInfo)InvokeApp("CompareConfirmedBoardSnapshot",view)!;
                bool result = (bool)InvokeApp("TryApplyOptimisticChangedSquaresFen",diff,view)!;
                Check(!result && ReadApp<string>("_currentFEN")==position && ReadApp<bool>("_awaitingRawBoardConfirmation"),
                    $"Incorrect early commit: {move} flip={flip} lifted={frame==lifted} count={diff.ChangedSquares}");
                InvokeApp("RefreshDisplayedArrows");
                Application.DoEvents();
                using var blank = PaintOverlay(overlay,box);
                Check(Colored(blank)==0,"Old paint during incomplete drop");
                rejected++;
            }
            InvokeApp("ReleaseConfirmedBoardHold");
            Press(true,src);
            InvokeApp("UpdateFenMousePause",true);
            Press(false,src);
            Check(!(bool)InvokeApp("UpdateFenMousePause",false)!, "A selection incurred a resample");
            SetApp("_showingMoves",false);
        }
        Console.WriteLine($"PASS: {rejected} unchanged, selected, lifted and mismatched frames");
    }
}
