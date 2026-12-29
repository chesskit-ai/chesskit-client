using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using ChessKit;

internal static partial class Program
{
    private static void TestBoardReplay(string output)
    {
        Directory.CreateDirectory(output);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, flags)!.GetValue(obj)!;
        static void Click(Form form, string name)
        {
            Button button = (Button)form.Controls[name]!;
            Check(button.Enabled, name + " disabled");
            button.PerformClick();
        }
        static void WaitFor(Func<bool> done, int timeout = 2500)
        {
            var watch = Stopwatch.StartNew();
            while (!done() && watch.ElapsedMilliseconds < timeout)
            {
                Application.DoEvents();
                Thread.Sleep(3);
            }
            Check(done(), "Replay timed out");
        }
        static Bitmap Frame(Form form)
        {
            var rect = form.ClientRectangle;
            var bitmap = new Bitmap(rect.Width, rect.Height);
            using var g = Graphics.FromImage(bitmap);
            using var e = new PaintEventArgs(g, rect);
            g.Clear(form.BackColor);
            form.GetType().GetMethod("OnPaint", flags)!.Invoke(form, [e]);
            foreach (Control c in form.Controls)
            {
                if (!c.Visible) continue;
                if (c.Width < 1 || c.Height < 1 || !rect.Contains(c.Bounds))
                {
                    Console.WriteLine($"Outside {form.Text}: {c.GetType().Name} {c.Text} {c.Bounds}");
                    Check(form is AnalysisBoardForm && c.AccessibleName != "Move replay", "Replay control clipped");
                    continue;
                }
                c.DrawToBitmap(bitmap, c.Bounds);
            }
            return bitmap;
        }
        static Form Open(AnalysisBoardForm host)
        {
            var type = typeof(AnalysisBoardForm).GetNestedType("MoveReplay", BindingFlags.NonPublic)!;
            var replay = (Form)Activator.CreateInstance(type, host)!;
            replay.StartPosition = FormStartPosition.Manual;
            replay.Location = new Point(-9000, -9000);
            replay.Show(host);
            Application.DoEvents();
            return replay;
        }
        static void LayoutCheck(Form r)
        {
            var surface = Field<Rectangle>(r, "_surface");
            foreach (Control c in r.Controls)
            {
                Check(r.ClientRectangle.Contains(c.Bounds), "Out of bounds: " + c.AccessibleName);
                Check(!surface.IntersectsWith(c.Bounds), "Board overlaps " + c.Text);
                if (c.Text.Length > 0 && c is Label or Button)
                    Check(TextRenderer.MeasureText(c.Text, c.Font).Width <= c.Width, "Text clipped: " + c.Text);
                foreach (Control other in r.Controls)
                    if (c != other) Check(!c.Bounds.IntersectsWith(other.Bounds), c.Text + " overlaps " + other.Text);
            }
        }

        using var host = new AnalysisBoardForm { StartPosition = FormStartPosition.Manual, Location = new(-9000, -9000) };
        host.Show();
        Application.DoEvents();
        void CheckSidebar()
        {
            var visible = host.Controls.Cast<Control>().Where(c => c.Visible).ToArray();
            foreach (var c in visible)
            {
                Check(c.Height > 0 && c.Width > 0 && host.ClientRectangle.Contains(c.Bounds),
                    $"Invalid bounds {host.Size} {c.Text} {c.GetType().Name} {c.Bounds}");
                foreach (var other in visible)
                    if (other != c)
                        Check(!c.Bounds.IntersectsWith(other.Bounds), $"Overlap {host.Size} {c.Text} {c.GetType().Name} {c.Bounds} and {other.Text} {other.Bounds}");
            }
        }
        foreach (var size in new[] { new Size(920, 760), new Size(1160, 900), new Size(1280, 1024), new Size(1640, 1200) })
        {
            host.Size = size;
            CheckSidebar();
            if (Field<Button>(host, "_analysisTab").Visible)
            {
                foreach (string tab in new[] { "_matchTab", "_movesTab", "_analysisTab" })
                {
                    Field<Button>(host, tab).PerformClick();
                    CheckSidebar();
                    if (size.Width == 920)
                    {
                        using var picture = Frame(host);
                        picture.Save(Path.Combine(output, tab + ".png"));
                    }
                }
            }
        }
        host.Size = new Size(1160, 900);
        typeof(AnalysisBoardForm).GetField("_openingBookEnabled", flags)!.SetValue(host, true);
        typeof(AnalysisBoardForm).GetMethod("LayoutControls", flags)!.Invoke(host, null);
        Field<Button>(host, "_bookTab").PerformClick();
        CheckSidebar();
        typeof(AnalysisBoardForm).GetField("_openingBookEnabled", flags)!.SetValue(host, false);
        typeof(AnalysisBoardForm).GetMethod("LayoutControls", flags)!.Invoke(host, null);
        CheckSidebar();
        var entry = Field<Button>(host, "_moveReplayButton");
        Check(!entry.Bounds.IntersectsWith(Field<Label>(host, "_turnLabel").Bounds), "Replay button overlaps turn");
        Check(!entry.Bounds.IntersectsWith(Field<TextBox>(host, "_fenTextBox").Bounds), "Replay button overlaps FEN");
        using (var picture = Frame(host)) picture.Save(Path.Combine(output, "analysis.png"));
        using (var r = Open(host))
        {
            var timer = Field<System.Windows.Forms.Timer>(r, "_timer");
            var clock = Field<Stopwatch>(r, "_clock");
            int Ply() => Field<int>(r, "_index");
            var min = Field<NumericUpDown>(r, "_minTravel");
            var max = Field<NumericUpDown>(r, "_maxTravel");
            Check(!timer.Enabled && !min.Enabled && !max.Enabled && Ply() == 0, "Default mode");
            LayoutCheck(r);
            using (var picture = Frame(r)) picture.Save(Path.Combine(output, "instant.png"));
            Click(r, "Next move");
            Check(Ply() == 1 && !timer.Enabled && !Field<bool>(r, "_active"), "Instant move should settle immediately");
            Click(r, "Natural");
            Check(min.Enabled && max.Enabled, "Range controls inactive");
            min.Value = 900;
            Check(max.Value == 900, "Raising minimum");
            max.Value = 600;
            Check(min.Value == 600, "Lowering maximum");
            min.Value = 500;
            max.Value = 780;
            Click(r, "Go to start");
            Click(r, "Play");
            WaitFor(() => clock.ElapsedMilliseconds >= 195);
            Click(r, "Play");
            long paused = clock.ElapsedTicks;
            Check(!timer.Enabled && !clock.IsRunning && Field<bool>(r, "_active"), "Pause did not freeze");
            Click(r, "Natural");
            Check(Field<bool>(r, "_active") && clock.ElapsedTicks == paused, "Reselect restarted the move");
            using (var picture = Frame(r)) picture.Save(Path.Combine(output, "paused.png"));
            Click(r, "Flip board");
            Check(clock.ElapsedTicks == paused && Field<bool>(r, "_flip"), "Flip while paused");
            Click(r, "Flip board");
            Click(r, "Play");
            WaitFor(() => Ply() == 1);
            Click(r, "Instant");
            Check(Ply() == 1 && !min.Enabled && !Field<bool>(r, "_active"), "Mode change skipped a move");
            Click(r, "Natural");
            Click(r, "Go to start");
            Click(r, "Next move");
            Click(r, "Play");
            Click(r, "Instant");
            Check(Ply() == 1 && !timer.Enabled, "Switch during a paused move");
            Click(r, "Play");
            Check(Ply() == 2, "Instant playback skipped a move");
            Click(r, "Go to start");
            Click(r, "Natural");
            LayoutCheck(r);

            // Capture frames from wall-clock playback, not a reconstruction of the animation.
            var watch = Stopwatch.StartNew();
            int previous = 0;
            var frames = new List<Bitmap>();
            var timings = new List<int>();
            long due = 0;
            try
            {
                while (Ply() < 5 && watch.ElapsedMilliseconds < 10000)
                {
                    if (frames.Count == 0) Click(r, "Play");
                    Application.DoEvents();
                    if (watch.ElapsedMilliseconds >= due)
                    {
                        frames.Add(Frame(r));
                        timings.Add((int)watch.ElapsedMilliseconds);
                        due = watch.ElapsedMilliseconds + 42;
                    }
                    if (Ply() != previous)
                    {
                        int travel = Field<int>(r, "_travel"), rest = Field<int>(r, "_pause");
                        Check(Ply() == previous + 1 && travel is >= 500 and <= 780 && rest is >= 180 and <= 560, "Unexpected ply timing");
                        Console.WriteLine($"Ply {Ply()}: {travel} ms travel, {rest} ms pause");
                        previous = Ply();
                    }
                    Thread.Sleep(2);
                }
                Check(Ply() == 5 && frames.Count >= 12, "Insufficient playback");
                Click(r, "Play");
                Console.WriteLine($"Captured {frames.Count} frames in {watch.ElapsedMilliseconds} ms");
                string folder = Path.Combine(output, "frames");
                Directory.CreateDirectory(folder);
                File.WriteAllLines(Path.Combine(output, "times.txt"), timings.Select(t => t.ToString()));
                for (int i = 0; i < frames.Count; i++)
                    frames[i].Save(Path.Combine(folder, $"{i:D3}.png"), ImageFormat.Png);
            }
            finally
            {
                foreach (var frame in frames) frame.Dispose();
            }
            Click(r, "Previous move");
            Check(Ply() == 4 && !timer.Enabled, "Back");
            min.Value = max.Value = 120;
            Field<NumericUpDown>(r, "_maxPause").Value = 0;
            Click(r, "Play");
            WaitFor(() => !timer.Enabled, 5000);
            Check(Ply() == 16 && !r.Controls["Next move"]!.Enabled, "Castling example incomplete");
            using (var picture = Frame(r)) picture.Save(Path.Combine(output, "end.png"));
            Click(r, "Play");
            Check(Ply() == 0 && timer.Enabled, "Restart after end");
            r.Close();
            Check(!timer.Enabled, "Timer survived disposal");
        }
        Check(Field<int>(host, "_historyIndex") == 0, "Sample changed actual game");
        host.SetBoardFlipped(true);
        foreach (var move in new[] { "e2e4", "d7d5", "e4d5" })
            Check(host.TryApplyEngineMove(move, out _), "Unable to set up move " + move);
        var original = host.GetCurrentGamePgn();
        using (var replay = Open(host))
        {
            Check(Field<bool>(replay, "_flip") && Field<Array>(replay, "_line").Length == 4, "Not actual game");
            Check(Field<NumericUpDown>(replay, "_minTravel").Value == 120, "Lost session options");
            Click(replay, "Play");
            WaitFor(() => !Field<System.Windows.Forms.Timer>(replay, "_timer").Enabled);
            Check(Field<Chess.ChessBoard>(replay, "_position").ToFen() == Field<Chess.ChessBoard>(host, "_board").ToFen(), "Wrong final board");
            using (var picture = Frame(replay)) picture.Save(Path.Combine(output, "recorded.png"));
        }
        Check(host.GetCurrentGamePgn() == original && Field<int>(host, "_historyIndex") == 3, "Replay modified history");
        void CheckSpecial(string fen, string uci)
        {
            typeof(AnalysisBoardForm).GetMethod("LoadFenText", flags)!.Invoke(host, [fen]);
            Check(host.TryApplyEngineMove(uci, out _), "Invalid fixture: " + uci);
            using var replay = Open(host);
            Click(replay, "Play");
            WaitFor(() => !Field<System.Windows.Forms.Timer>(replay, "_timer").Enabled);
            Check(Field<Chess.ChessBoard>(replay, "_position").ToFen() == Field<Chess.ChessBoard>(host, "_board").ToFen(), "Special move: " + uci);
        }
        CheckSpecial("7k/2P5/8/8/8/8/8/K7 w - - 0 1", "c7c8q");
        CheckSpecial("k7/8/8/8/8/8/1p6/7K b - - 0 1", "b2b1n");
        CheckSpecial("k7/8/8/3pP3/8/8/8/K7 w - d6 0 2", "e5d6");
        CheckSpecial("4k3/8/8/8/8/8/8/R3K2R w KQ - 0 1", "e1c1");
        host.Close();
    }
}
