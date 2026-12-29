using ChessKit;
using OpenCvSharp.Extensions;
using Rect = OpenCvSharp.Rect;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;

internal static partial class Program
{
    private record Thumb(string title, int x, int y, int size);
    private record BrowserCase(string name, int[] pointer, int[] expected, Thumb[]? thumbs = null);
    private static void TestMixed(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Environment.SetEnvironmentVariable("CHESSKIT_REMOTE_ENGINE_ENABLED", "false");
        string dir = Path.Combine(args[2], "mixed");
        var cases = System.Text.Json.JsonSerializer.Deserialize<BrowserCase[]>(File.ReadAllText(Path.Combine(dir, "cases.json")))!;
        int errors = 0;
        var times = new List<double>();
        var main = new BrowserCase("original", [1998,710], [1675,382,633,633]);
        using var engine = new UCIEngine(args[3]);
        Check(Task.Run(engine.StartAsync).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() &&
            !engine.IsRemoteEngineActive, "Local Stockfish not ready");
        using var toolbar = new SettingsToolbarForm();
        typeof(SettingsToolbarForm).GetField("_engineManager", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(toolbar, new EngineManager(Path.GetDirectoryName(args[3])!, includeRemote: false));
        using var overlay = new OverlayForm();
        overlay.Region = new Region(Rectangle.Empty);
        _ = overlay.Handle;
        using var sheet = new Bitmap(1600, 1000);
        using var output = Graphics.FromImage(sheet);
        output.Clear(Color.FromArgb(22,22,25));
        var pictures = new Dictionary<string, string>
        {
            ["blue"] = "r4r1k/p6p/1pq2bb1/n2pB3/2pP2Q1/2P3N1/PP4PP/R4RK1 w - - 0 1",
            ["wood"] = "kB6/1b6/1R6/3NQ3/5p2/8/8/7K w - - 0 1",
            ["lined"] = "2r3kr/p2b2p1/1p3n2/8/2qP1N2/5QP1/PP2RPP1/4R1K1 w - - 0 1",
            ["sand"] = "5B2/6P1/p7/8/N7/kP6/2K5/8 b - - 0 1"
        };
        int panel = 0, generation = 0;
        Rect? prior = null;
        var focus = new BoardGrid.Focus();
        foreach (var test in cases.Prepend(main))
        {
            using var bitmap = new Bitmap(test == main ? args[1] : Path.Combine(dir, test.name + ".png"));
            using var frame = BitmapConverter.ToMat(bitmap);
            long start = Stopwatch.GetTimestamp();
            var found = BoardGrid.Find(frame, Point.Empty);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            var mouse = new Point(test.pointer[0], test.pointer[1]);
            var selected = BoardGrid.Nearest(found, mouse);
            int[] p = test.expected;
            bool ok = p[2] == 0 ? !found.Any(r => r.Contains(mouse.X, mouse.Y)) :
                selected is Rect tile && Math.Abs(tile.X - p[0]) <= 3 && Math.Abs(tile.Y - p[1]) <= 3 &&
                Math.Abs(tile.Width - p[2]) <= 4 && Math.Abs(tile.Height - p[3]) <= 4 && BoardGrid.StillVisible(frame, tile);
            var misses = new List<string>();
            foreach (var t in test.thumbs ?? [])
            {
                var b = new Rect(t.x,t.y,t.size,t.size);
                var hover = BoardGrid.Nearest(found, new Point(t.x+t.size/2, t.y+t.size/2));
                if (hover is not Rect h || Math.Abs(h.X-t.x)>4 || Math.Abs(h.Y-t.y)>4 || Math.Abs(h.Width-t.size)>5)
                   misses.Add(t.title + (BoardGrid.StillVisible(frame,b) ? "" : "*"));
            }
            Console.WriteLine($"{test.name}: {(ok ? "ok" : "FAIL")} {found.Length} tiles, missed: {string.Join(",",misses)}");
            Check(misses.Count == 0, "Missed browser thumbnail");
            if (!ok) errors++;
            if (test == main || test.name == "blue") Console.WriteLine(string.Join("; ", found.Select(t => $"{t.X},{t.Y}:{t.Width}")));
            if (!ok || p[2] == 0 || selected is not Rect current) continue;
            var old = prior ?? BoardGrid.Nearest(found, new Point(1150,400))!.Value;
            var thumbnails = found.Where(t => t != current).ToArray();
            focus.Cancel();
            Check(!focus.NeedsPreviewScan(thumbnails, mouse, 390, 0), "Scanned while crossing");
            Check(focus.NeedsPreviewScan(thumbnails, mouse, 480, 0), "Missed new preview");
            Check(!focus.NeedsPreviewScan(thumbnails, mouse, 960, 490), "Repeated scan");
            Check(!focus.NeedsPreviewScan(found, mouse, 1000, 490), "Already on a known board");
            Check(focus.Poll(found, old, mouse, 1000) == null, "Switched before dwell");
            Check((focus.Poll(found, old, mouse, 1091) ?? old) == current, "Stuck on thumbnail");
            prior = current;
            var anchor = BoardGrid.ToolbarAnchor(current, found,new Rectangle(Point.Empty,bitmap.Size),toolbar.Width,toolbar.Height);
            Check(!found.Any(t=>anchor.IntersectsWith(new Rectangle(t.X,t.Y,t.Width,t.Height))), "Bar covers a puzzle");
            Check(!(test.thumbs ?? []).Any(t => anchor.IntersectsWith(new Rectangle(t.x,t.y,t.size,t.size))),
                "Toolbar intersects a browser thumbnail");
            if (!pictures.TryGetValue(test.name, out var fen)) continue;
            var result = Task.Run(() => engine.GetBestMoveAsync(fen, 500, 9, fixedDepthOnly: true))
                .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            string uci = result.Variations.First().Moves.First();
            Check(Predict(fen, uci) != null, "Invalid engine line");
            var arrow = new MoveArrow { FromFile = uci[0] - 'a', FromRank = uci[1] - '1', ToFile = uci[2] - 'a',
                ToRank = uci[3] - '1', MovingSide = fen.Split(' ')[1][0], Depth = 9, Strength = 1 };
            var rect = new Rectangle(current.X, current.Y, current.Width, current.Height);
            var other = thumbnails.First();
            var stale = new Rectangle(other.X,other.Y,other.Width,other.Height);
            overlay.ShowMoveArrows(stale, [arrow], ++generation, 60000);
            overlay.HideArrows(++generation, false);
            overlay.SetBoardScreenPosition(rect);
            overlay.ShowMoveArrows(rect, [arrow], ++generation, 60000);
            overlay.ShowMoveArrows(stale, [arrow], generation - 2, 60000);
            Application.DoEvents();
            using var oldFrame = PaintOverlay(overlay, stale);
            using var painted = PaintOverlay(overlay, rect);
            Check(Colored(oldFrame) == 0 && Colored(painted) > 10, "Stale preview output");
            using var canvas = new Bitmap(bitmap);
            using var g = Graphics.FromImage(canvas);
            using var attr = new ImageAttributes();
            attr.SetColorKey(Color.Magenta, Color.Magenta);
            attr.SetColorMatrix(new ColorMatrix { Matrix33 = (float)overlay.Opacity });
            g.DrawImage(painted, rect, 0, 0, painted.Width, painted.Height, GraphicsUnit.Pixel, attr);
            using var bar = new Bitmap(toolbar.Width, toolbar.Height);
            using (var graphics = Graphics.FromImage(bar))
            using (var paint = new PaintEventArgs(graphics, toolbar.ClientRectangle))
                toolbar.GetType().GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(toolbar, [paint]);
            g.DrawImageUnscaled(bar, anchor.Location);
            Point[] pointer = [mouse, new(mouse.X, mouse.Y + 21), new(mouse.X + 6, mouse.Y + 15), new(mouse.X + 14, mouse.Y + 15)];
            g.FillPolygon(Brushes.White, pointer);
            g.DrawPolygon(Pens.Black, pointer);
            canvas.Save(Path.Combine(dir,test.name + "-overlay.png"), ImageFormat.Png);
            int x = panel % 2 * 800, y = panel / 2 * 500;
            output.DrawString($"{test.name}   |   {current.Width}px   |   {uci}", SystemFonts.MessageBoxFont!, Brushes.White, x + 12, y + 6);
            output.DrawImage(canvas,new Rectangle(x + 5,y + 30,790,450));
            panel++;
        }
        sheet.Save(Path.Combine(args[2], "mixed-preview.png"), ImageFormat.Png);
        Console.WriteLine($"Median {times.Order().ElementAt(times.Count/2):F2}ms");
        Check(errors == 0, $"{errors} preview errors");
        Console.WriteLine($"PASS: {_checks} mixed checks");
    }
    private static void TestGrid(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Environment.SetEnvironmentVariable("CHESSKIT_REMOTE_ENGINE_ENABLED", "false");
        using var bitmap = new Bitmap(args[1]);
        using var frame = BitmapConverter.ToMat(bitmap);
        var found = BoardGrid.Find(frame, Point.Empty);
        Console.WriteLine(string.Join("; ", found.Select(b => $"{b.X},{b.Y} {b.Width}")));
        Check(found.Length == 2, "Landing page should have exactly two usable boards");
        Check(found.Contains(new Rect(562, 845, 336, 336)) && found.Contains(new Rect(1623, 845, 336, 336)), "Wrong board crop");
        var left = found.MinBy(b => b.X);
        var right = found.MaxBy(b => b.X);
        var focus = new BoardGrid.Focus();
        Check(BoardGrid.Nearest(found, new Point(1260, 1000), left) == left, "Left side of gap");
        Check(BoardGrid.Nearest(found, new Point(1261, 1000), left) == right, "Right side of gap");
        for (int i = 0; i < 250; i++)
            Check(focus.Poll(found, left, new Point(1260 + i % 2, 935), i * 18) == null, "Midpoint jitter switched boards");
        Check(focus.Poll(found, left, new Point(1660, 913), 5000) == null, "No dwell");
        Check(focus.Poll(found, left, new Point(1670, 917), 5100) == right, "Dwell reset inside same board");
        Check(focus.Poll(found, left, new Point(745, 910), 5110) == null, "Return to active kept request");
        var third = new Rect(2080, 550, 274, 274);
        Rect[] trio = [left, right, third];
        Check(focus.Poll(trio, left, new Point(1660, 930), 5200) == null, "Crossing triggered focus");
        Check(focus.Poll(trio, left, new Point(2100, 580), 5250) == null, "Crossing stole pending time");
        Check(focus.Poll(trio, left, new Point(2100, 580), 5340) == third, "Wrong final board");
        focus.Cancel();
        Check(focus.Poll(trio, left, new Point(2100, 580), 5600) == null, "Layout reset kept pending time");
        Check(BoardGrid.Nearest([new Rect(0, 0, 500, 500), new Rect(550, 0, 200, 200)], new Point(505, 100))?.X == 0,
            "Nearest board must use edges, not centers");
        Check(BoardGrid.StillVisible(frame, left) && BoardGrid.StillVisible(frame, right), "Valid crop rejected");
        Check(!BoardGrid.StillVisible(frame, new Rect(left.X, left.Y - 56, left.Width, left.Height)), "Scrolled crop accepted");
        var negative = BoardGrid.Find(frame, new Point(-2600, -250));
        Check(negative.Contains(new Rect(-2038, 595, 336, 336)), "Wrong monitor origin");
        var times = new List<double>();
        for (int i = 0; i < 15; i++)
        {
            long start = Stopwatch.GetTimestamp();
            BoardGrid.Find(frame, Point.Empty);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        Console.WriteLine($"Local landing frame {bitmap.Width}x{bitmap.Height}: median {times.Order().ElementAt(7):F2}ms");

        using var engine = new UCIEngine(args[3]);
        Check(Task.Run(engine.StartAsync).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult() &&
            !engine.IsRemoteEngineActive, "Local Stockfish not ready");
        using var toolbar = new SettingsToolbarForm();
        typeof(SettingsToolbarForm).GetField("_engineManager", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(toolbar, new EngineManager(Path.GetDirectoryName(args[3])!, includeRemote: false));
        var screen = Screen.PrimaryScreen!.WorkingArea;
        var demoArea = Rectangle.Inflate(screen, -12, -12);
        Rect[] pair = [new(demoArea.Left + 12, demoArea.Top + 120, 214, 214), new(demoArea.Right - 226, demoArea.Top + 120, 214, 214)];
        foreach (var b in pair)
        {
            toolbar.UpdateGridPosition(b, pair, demoArea);
            Check(toolbar.Bounds == BoardGrid.ToolbarAnchor(b, pair, demoArea, toolbar.Width, toolbar.Height),
                "Actual toolbar not docked at expected location");
        }
        using var overlay = new OverlayForm();
        overlay.Region = new Region(Rectangle.Empty);
        _ = overlay.Handle;
        using var sheet = new Bitmap(1220, 880);
        using var page = Graphics.FromImage(sheet);
        page.Clear(Color.FromArgb(21, 21, 24));
        var landing = new Rectangle(53, 72, 2419, 1251);
        var arrows = new Dictionary<string, string>();
        int generation = 0;
        void Replay(Bitmap surface, Rect[] map, Rect active, Rectangle window, string fen, bool flipped, int panel)
        {
            if (!arrows.TryGetValue(fen, out var uci))
            {
                var result = Task.Run(() => engine.GetBestMoveAsync(fen, 500, 9, fixedDepthOnly: true))
                    .WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                uci = result.Variations.First().Moves.First();
                Check(Predict(fen, uci) != null, "Invalid engine line");
                arrows.Add(fen, uci);
            }
            var arrow = new MoveArrow { FromFile = uci[0] - 'a', FromRank = uci[1] - '1', ToFile = uci[2] - 'a',
                ToRank = uci[3] - '1', MovingSide = fen.Split(' ')[1][0], Depth = 9, Strength = 1, IsFlipped = flipped };
            var rect = new Rectangle(active.X, active.Y, active.Width, active.Height);
            var prev = map.First(b => b != active);
            var prevRect = new Rectangle(prev.X, prev.Y, prev.Width, prev.Height);
            int old = ++generation;
            overlay.ShowMoveArrows(prevRect, [arrow], old, 60000);
            overlay.HideArrows(++generation, false);
            overlay.SetBoardScreenPosition(rect);
            overlay.ShowMoveArrows(prevRect, [arrow], old, 60000);
            using var clear = PaintOverlay(overlay, rect);
            Check(Colored(clear) == 0, "Previous result returned after clear");
            overlay.ShowMoveArrows(rect, [arrow], ++generation, 60000);
            overlay.ShowMoveArrows(prevRect, [arrow], old, 60000);
            Application.DoEvents();
            using var oldFrame = PaintOverlay(overlay, prevRect);
            using var fresh = PaintOverlay(overlay, rect);
            Check(Colored(oldFrame) == 0 && Colored(fresh) > 10, $"Arrow rendered on wrong board {panel}");
            bool Marked(int file, int rank)
            {
                int col = flipped ? 7 - file : file, row = flipped ? rank : 7 - rank;
                for (int y = row * rect.Height / 8; y < (row + 1) * rect.Height / 8; y++)
                for (int x = col * rect.Width / 8; x < (col + 1) * rect.Width / 8; x++)
                    if (fresh.GetPixel(x, y).ToArgb() != Color.Magenta.ToArgb()) return true;
                return false;
            }
            Check(Marked(arrow.FromFile, arrow.FromRank) && Marked(arrow.ToFile, arrow.ToRank), $"Wrong endpoints {uci}");
            int width = toolbar.Width;
            var anchor = BoardGrid.ToolbarAnchor(active, map, window, width, toolbar.Height);
            Check(!map.Any(b => anchor.IntersectsWith(new Rectangle(b.X, b.Y, b.Width, b.Height))), "Toolbar covers a board");
            if (panel is 0 or 1) Check(anchor.Bottom <= active.Y - 22, "Toolbar covers player name");
            if (panel < 0) return;
            using var canvas = new Bitmap(surface);
            using var g = Graphics.FromImage(canvas);
            using var attr = new ImageAttributes();
            attr.SetColorKey(Color.Magenta, Color.Magenta);
            attr.SetColorMatrix(new ColorMatrix { Matrix33 = (float)overlay.Opacity });
            g.DrawImage(fresh, rect, 0, 0, fresh.Width, fresh.Height, GraphicsUnit.Pixel, attr);
            using var bar = new Bitmap(toolbar.Width, toolbar.Height);
            using (var graphics = Graphics.FromImage(bar))
            using (var paint = new PaintEventArgs(graphics, toolbar.ClientRectangle))
                toolbar.GetType().GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(toolbar, [paint]);
            g.DrawImageUnscaled(bar, anchor.Location);
            var mouse = new Point(active.X + active.Width / 4, active.Y + active.Height / 4);
            Check(BoardGrid.Nearest(map, mouse) == active, "Visual target mismatch");
            Point[] pointer = [mouse, new(mouse.X, mouse.Y + 21), new(mouse.X + 6, mouse.Y + 15), new(mouse.X + 14, mouse.Y + 15)];
            g.FillPolygon(Brushes.White, pointer);
            g.DrawPolygon(Pens.Black, pointer);
            var crop = panel < 2 ? new Rectangle(anchor.Left - 8, active.Y - 78, anchor.Width + 16, active.Height + 114)
                : new Rectangle(Point.Empty, surface.Size);
            int x = panel % 2 * 610, y = panel / 2 * 440;
            double scale = Math.Min(600d / crop.Width, 402d / crop.Height);
            int w = (int)(crop.Width * scale), h = (int)(crop.Height * scale);
            page.DrawString($"Focus {panel + 1}   |   {active.X}, {active.Y}   |   {uci}   |   {(flipped ? "Black below" : "White below")}",
                SystemFonts.MessageBoxFont!, Brushes.White, x + 20, y + 6);
            page.DrawImage(canvas, new Rectangle(x + (610 - w) / 2, y + 28, w, h), crop, GraphicsUnit.Pixel);
        }
        const string leftFen = "r1bqk2r/ppp1bppp/1nn5/4p3/8/2N1P1P1/PP1PNPBP/R1BQ1RK1 b kq - 1 1";
        const string rightFen = "r2qkb1r/1Qp2p2/4b3/nBPp1p2/3P2pp/P1N1P3/3N1PPP/R3K2R b kq - 0 1";
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var properties = App.GetProperties(flags).ToDictionary(p => p.Name);
        var fields = App.GetFields(flags).ToDictionary(f => f.Name);
        var reset = App.GetMethod("ResetExternalBoardAnalysisForBoardSwitch", flags)!;
        var normalize = App.GetMethod("NormalizeExternalDetectedFen", flags)!;
        var highlight = App.GetMethod("TryApplyStaticLastMoveHighlightTurnHint", flags)!;
        fields["_analysisBothEnabled"].SetValue(null, true);
        fields["_overlay"].SetValue(null, overlay);
        fields["_arrowDisplayGeneration"].SetValue(null, 100);
        for (int i = 0; i < 10; i++)
        {
            bool flip = i % 2 == 1;
            string expected = flip ? rightFen : leftFen;
            string raw = flip ? (string)App.GetMethod("Rotate180", flags)!.Invoke(null, [expected])! : expected;
            properties["_currentFEN"].SetValue(null, flip ? leftFen : rightFen);
            properties["_lastArrowSourceFEN"].SetValue(null, flip ? leftFen : rightFen);
            properties["_externalOrientationLockedForCurrentGame"].SetValue(null, true);
            properties["_externalBoardDetectedFlipped"].SetValue(null, !flip);
            int previousSession = (int)fields["_analysisSessionVersion"].GetValue(null)!;
            int previousGeneration = (int)fields["_arrowDisplayGeneration"].GetValue(null)!;
            reset.Invoke(null, ["grid smoke"]);
            Check((int)fields["_analysisSessionVersion"].GetValue(null)! > previousSession &&
                (int)fields["_arrowDisplayGeneration"].GetValue(null)! > previousGeneration, "Stale work retained");
            Check((string)properties["_currentFEN"].GetValue(null)! == "" &&
                (string)properties["_lastArrowSourceFEN"].GetValue(null)! == "", "Position leaked between boards");
            object?[] parameters = [raw, null, null];
            string normalized = (string)normalize.Invoke(null, parameters)!;
            Check((bool?)parameters[1] == flip && normalized.Split(' ')[0] == expected.Split(' ')[0],
                $"Orientation leaked on switch {i}: flipped={parameters[1]} fen={normalized}");
            properties["_externalBoardDetectedFlipped"].SetValue(null, flip);
            using var crop = new OpenCvSharp.Mat(frame, flip ? right : left);
            highlight.Invoke(null, [normalized, crop]);
            Check((char)properties["_inferredSideToMove"].GetValue(null)! == 'b', $"Wrong side from last-move highlights {i}");
        }
        fields["_overlay"].SetValue(null, null);
        var host = new IntPtr(123);
        properties["_trackedHwnd"].SetValue(null, host);
        properties["_lastTrackedBox"].SetValue(null, left);
        App.GetMethod("RememberGrid", flags)!.Invoke(null, [host, landing, found]);
        var dragWindow = App.GetMethod("TranslateGridWithWindow", flags)!;
        var gridFocus = (BoardGrid.Focus)fields["_gridFocus"].GetValue(null)!;
        foreach (var (dx, dy) in new[] { (1, 0), (3, -2), (-1058, -2), (-2560, -350), (-2560, -350), (0, 0) })
        {
            var win = new WindowTracker.RECT { Left = landing.X + dx, Right = landing.Right + dx,
                Top = landing.Y + dy, Bottom = landing.Bottom + dy };
            dragWindow.Invoke(null, [win]);
            var shifted = (Rect[])fields["_gridBoards"].GetValue(null)!;
            var active = (Rect)properties["_lastTrackedBox"].GetValue(null)!;
            Check(active.X == left.X + dx && active.Y == left.Y + dy && shifted.Contains(active), "Drag lost selected board");
            Check(shifted.Contains(new Rect(right.X + dx, right.Y + dy, right.Width, right.Height)), "Drag lost other boards");
            Check(gridFocus.Poll(shifted, active, new Point(active.X + 32, active.Y + 32), 0) == null, "Drag changed focus");
            var shiftedArea = (Rectangle)fields["_gridBounds"].GetValue(null)!;
            var bar = BoardGrid.ToolbarAnchor(active, shifted, shiftedArea, toolbar.Width, toolbar.Height);
            Check(shiftedArea.Contains(bar) && bar.Bottom < active.Y && Math.Abs(bar.Left + bar.Width / 2 - active.X - active.Width / 2) <= 1, "Drag lost toolbar");
        }
        var lost = App.GetMethod("GridCropDisappeared", flags)!;
        using (var tile = new OpenCvSharp.Mat(frame, left))
        {
            Check(!(bool)lost.Invoke(null, [tile, left])!, "Valid board vanished");
            var start = Stopwatch.GetTimestamp();
            for (int i = 0; i < 100; i++)
                BoardGrid.StillVisible(tile, new Rect(0, 0, tile.Width, tile.Height));
            Console.WriteLine($"Active crop check: {Stopwatch.GetElapsedTime(start).TotalMilliseconds / 100:F3}ms");
        }
        using (var absent = new OpenCvSharp.Mat(frame, new Rect(left.X, left.Y - 56, left.Width, left.Height)))
        {
            properties["_currentFEN"].SetValue(null, leftFen);
            Check((bool)lost.Invoke(null, [absent, left])!, "Scrolled content not invalidated");
            Check((bool)fields["_gridCropLost"].GetValue(null)! && (string)properties["_currentFEN"].GetValue(null)! == "",
                "Stale board still usable");
            App.GetMethod("RememberGrid", flags)!.Invoke(null, [host, landing, found]);
            Check(!(bool)fields["_gridCropLost"].GetValue(null)!, "Grid did not recover");
        }
        properties["_trackedHwnd"].SetValue(null, IntPtr.Zero);
        properties["_lastTrackedBox"].SetValue(null, null);
        generation = (int)fields["_arrowDisplayGeneration"].GetValue(null)!;
        Replay(bitmap, found, left, landing, leftFen, false, 0);
        Replay(bitmap, found, right, landing, rightFen, true, 1);
        var boards = new List<Rect>();
        var images = new Dictionary<char, Bitmap>();
        foreach (char c in "KQRBNPkqrbnp")
        {
            using var stream = typeof(OverlayForm).Assembly.GetManifestResourceStream(
                $"ChessKit.Assets.AnalysisBoardPieces.{(char.IsUpper(c) ? 'w' : 'b')}{char.ToUpperInvariant(c)}.png")!;
            images.Add(c, new Bitmap(stream));
        }
        using var grid = new Bitmap(1100, 874);
        using var draw = Graphics.FromImage(grid);
        void PaintGrid(bool uniform = false)
        {
            draw.Clear(Color.FromArgb(32, 34, 37));
            int id = 0;
            foreach (var b in boards)
            {
                bool flip = !uniform && (id++ & 1) != 0;
                string fen = flip ? rightFen : leftFen;
                int idx = 0;
                foreach (char c in fen.Split(' ')[0])
                {
                    if (c == '/') continue;
                    for (int n = 0; n < (char.IsDigit(c) ? c - '0' : 1); n++, idx++)
                    {
                        int sq = flip ? 63 - idx : idx;
                        int r = sq / 8, f = sq % 8;
                        var cell = Rectangle.FromLTRB(b.X + b.Width * f / 8, b.Y + b.Height * r / 8,
                            b.X + b.Width * (f + 1) / 8, b.Y + b.Height * (r + 1) / 8);
                        var light = flip ? Brushes.AliceBlue : Brushes.Cornsilk;
                        var dark = flip ? Brushes.SlateGray : Brushes.DarkSeaGreen;
                        draw.FillRectangle((r + f) % 2 == 0 ? light : dark, cell);
                        if (!char.IsDigit(c)) draw.DrawImage(images[c], cell);
                    }
                }
            }
        }
        foreach (var layout in new[] { (3, 2, 314, 35), (4, 3, 243, 14), (5, 4, 190, 6), (2, 2, 380, 0), (5, 4, 180, 15) })
        {
            var (cols, rows, side, gap) = layout;
            boards.Clear();
            for (int r = 0; r < rows; r++)
            for (int f = 0; f < cols; f++)
                boards.Add(new Rect(30 + f * (side + gap), 55 + r * (side + gap), side, side));
            PaintGrid();
            using var mat = BitmapConverter.ToMat(grid);
            var tiles = BoardGrid.Find(mat, Point.Empty);
            Console.WriteLine($"Grid {cols}x{rows}, {side}px gap {gap}: {tiles.Length}/{boards.Count}");
            Check(tiles.Length == boards.Count, "Wrong tile count: " + string.Join(" ", tiles.Select(t => $"{t.X},{t.Y}:{t.Width}")));
            var current = tiles.First();
            long clock = 0;
            foreach (var tile in boards)
            {
                var pt = new Point(tile.X + tile.Width / 2, tile.Y + tile.Height / 2);
                var nearest = BoardGrid.Nearest(tiles, pt)!.Value;
                Check(Math.Abs(nearest.X - tile.X) <= 1 && Math.Abs(nearest.Y - tile.Y) <= 1 && Math.Abs(nearest.Width - tile.Width) <= 1, "Inexact grid");
                Check(focus.Poll(tiles, current, pt, clock += 150) == null, "Premature focus");
                var moved = focus.Poll(tiles, current, pt, clock += 120);
                Check((moved ?? current) == nearest, "Did not follow pointer");
                current = nearest;
                bool flip = boards.IndexOf(tile) % 2 == 1;
                int panel = cols == 3 && tile == boards[4] ? 2 : cols == 4 && tile == boards[7] ? 3 : -1;
                Replay(grid, tiles, current, new Rectangle(Point.Empty, grid.Size), flip ? rightFen : leftFen, flip, panel);
            }
            PaintGrid(true);
            using var same = BitmapConverter.ToMat(grid);
            var uniformTiles = BoardGrid.Find(same, Point.Empty);
            Check(uniformTiles.Length == boards.Count && boards.All(b => uniformTiles.Contains(b)),
                $"Repeated {side}px tiles: " + string.Join(" ", uniformTiles.Select(t => $"{t.X},{t.Y}:{t.Width}")));
        }
        foreach (int side in new[] { 180, 191, 225, 264, 333, 384, 412, 488 })
        foreach (int scroll in new[] { 0, 57, 110, 231, 470, 719 })
        {
            boards.Clear();
            boards.Add(new Rect(17, 146 - scroll, side, side));
            boards.Add(new Rect(567, 48 - scroll, 280, 280));
            boards.Add(new Rect(567, 377 - scroll, 305, 305));
            PaintGrid();
            using var mat = BitmapConverter.ToMat(grid);
            var tiles = BoardGrid.Find(mat, Point.Empty);
            var visible = boards.Where(b => b.Y >= 0).ToArray();
            Check(tiles.Length == visible.Length && visible.All(b => tiles.Contains(b)),
                $"Resize/scroll {side}px {scroll}: " + string.Join(" ", tiles.Select(t => $"{t.X},{t.Y}:{t.Width}")));
        }
        var missed = new List<string>();
        foreach (int side in new[] { 180, 191, 200, 206, 214, 225, 233, 241, 252, 268, 288, 295, 308, 315, 325, 336, 359, 380, 420 })
        {
            draw.Clear(Color.FromArgb(25, 24, 23));
            boards.Clear();
            for (int i = 0; i < 4; i++)
            {
                var src = i % 2 == 0 ? left : right;
                var tile = new Rect(10 + (side + 8) * (i % 2), 8 + (side + 8) * (i / 2), side, side);
                boards.Add(tile);
                draw.DrawImage(bitmap, new Rectangle(tile.X, tile.Y, side, side),
                    new Rectangle(src.X, src.Y, src.Width, src.Height), GraphicsUnit.Pixel);
            }
            using var scaled = BitmapConverter.ToMat(grid);
            var matches = BoardGrid.Find(scaled, Point.Empty);
            foreach (var target in boards)
            {
                bool hit = matches.Any(b => Math.Abs(b.X - target.X) <= 1 && Math.Abs(b.Y - target.Y) <= 1 &&
                    Math.Abs(b.Width - side) <= 1 && BoardGrid.StillVisible(scaled, b));
                if (!hit) missed.Add($"{side}@{target.X},{target.Y}");
            }
            Check(matches.Length <= 4, "False tile created at fractional zoom");
        }
        Check(missed.Count == 0, "Missed screenshot tiles: " + string.Join(" ", missed));
        if (args.Contains("--native-grid"))
        {
            boards.Clear();
            for (int i = 0; i < 6; i++)
                boards.Add(new Rect(27 + i % 3 * 228, 70 + i / 3 * 228, 212, 212));
            PaintGrid();
            using var hostForm = new Form
            {
                Text = "ChessKit local grid smoke test", FormBorderStyle = FormBorderStyle.None,
                ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                Bounds = new Rectangle(screen.Left + 22, screen.Top + 20, Math.Min(1020, screen.Width - 65), 563),
                BackgroundImage = grid, BackgroundImageLayout = ImageLayout.None, TopMost = true
            };
            hostForm.Show();
            var scan = App.GetMethod("VisibleGridBoards", flags)!;
            var changeBoard = App.GetMethod("SwitchTrackedExternalWindow", flags)!;
            fields["_settingsToolbar"].SetValue(null, toolbar);
            fields["_overlay"].SetValue(null, overlay);
            properties["_isTracking"].SetValue(null, true);
            Rect[] Scan(Form window)
            {
                window.Refresh();
                Application.DoEvents();
                Thread.Sleep(125);
                Application.DoEvents();
                var actual = window.Bounds;
                Bitmap PaintWindow()
                {
                    var painted = new Bitmap(window.Width, window.Height);
                    window.DrawToBitmap(painted, window.ClientRectangle);
                    return painted;
                }
                using var capture = args.Contains("--paint-window") ? PaintWindow()
                    : ScreenCapture.CaptureRegionGdi(window.Bounds, out actual);
                using var mat = BitmapConverter.ToMat(capture);
                return (Rect[])scan.Invoke(null, [mat, actual, window.Handle])!;
            }
            foreach (int dx in new[] { 0, 3, 10 })
            {
                hostForm.Left += dx;
                var tiles = Scan(hostForm);
                Console.WriteLine($"Window at {hostForm.Bounds}: {tiles.Length} boards");
                Check(tiles.Length == 6, "Native grid missing visible boards");
                foreach (var b in boards)
                    Check(tiles.Contains(new Rect(b.X + hostForm.Left, b.Y + hostForm.Top, b.Width, b.Height)), "Native tile misaligned");
                Check(WindowTracker.TryGetWindowRect(hostForm.Handle, out var hostWindow), "No host bounds");
                App.GetMethod("RememberGrid", flags)!.Invoke(null, [hostForm.Handle, hostForm.Bounds, tiles]);
                fields["_arrowDisplayGeneration"].SetValue(null, generation);
                foreach (var b in tiles.Concat(tiles.Reverse().Skip(1)))
                {
                    properties["_lastArrowSourceFEN"].SetValue(null, leftFen);
                    properties["_currentFEN"].SetValue(null, leftFen);
                    changeBoard.Invoke(null, [hostForm.Handle, b, hostWindow, "smoke", null, null]);
                    Application.DoEvents();
                    Check((Rect?)properties["_lastTrackedBox"].GetValue(null) == b, "Wrong selected window tile");
                    Check((string)properties["_lastArrowSourceFEN"].GetValue(null)! == "", "Cached arrows carried over");
                    Check(toolbar.Bounds == BoardGrid.ToolbarAnchor(b, tiles, hostForm.Bounds, toolbar.Width, toolbar.Height),
                        $"Wrong live toolbar anchor: {toolbar.Bounds} for {b}");
                }
                generation = (int)fields["_arrowDisplayGeneration"].GetValue(null)!;
                Check(Scan(hostForm).Length == 6, "Toolbar interferes with native grid");
            }
            using var cover = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, TopMost = true,
                Bounds = new Rectangle(hostForm.Left + boards[0].X, hostForm.Top + boards[0].Y, 212, 212) };
            cover.Show();
            Check(Scan(hostForm).Length == 5, "Occluded board remained visible");
            cover.Close();
            Check(Scan(hostForm).Length == 6, "Revealed board was not recovered");
            toolbar.SetBoardVisible(false);
            toolbar.Hide();
            fields["_settingsToolbar"].SetValue(null, null);
            fields["_overlay"].SetValue(null, null);
            hostForm.Close();
        }
        foreach (var image in images.Values) image.Dispose();
        sheet.Save(Path.Combine(args[2], "board-focus.png"), ImageFormat.Png);
        Console.WriteLine($"PASS: {_checks} grid checks");
    }

    private static Bitmap PaintOverlay(OverlayForm overlay, Rectangle rect)
    {
        var image = new Bitmap(rect.Width, rect.Height);
        using var canvas = Graphics.FromImage(image);
        canvas.Clear(Color.Magenta);
        canvas.TranslateTransform(overlay.Left - rect.X, overlay.Top - rect.Y);
        using var paint = new PaintEventArgs(canvas, overlay.ClientRectangle);
        overlay.GetType().GetMethod("OnPaint", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(overlay, [paint]);
        return image;
    }

    private static int Colored(Bitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y += 2)
        for (int x = 0; x < bitmap.Width; x += 2)
            if (bitmap.GetPixel(x, y).ToArgb() != Color.Magenta.ToArgb()) count++;
        return count;
    }
}
