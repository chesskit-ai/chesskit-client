using System.Reflection;
using ChessKit;

internal static partial class Program
{
    private static void TestHostPromotion(string path)
    {
        using var photo = new Bitmap(path);
        const string fen = "8/2P5/3K4/1B6/P7/8/k7/8 w - - 0 1";
        for (int dx = -3; dx <= 3; dx++)
        for (int dy = -3; dy <= 3; dy++)
        {
            var obs = Observation(fen, "c7c8q") with
                { BoardBounds = new Rectangle(16+dx, 12+dy, 920, 920), Flipped = false };
            AutoMoveController.TryGetPoints(obs, out _, out var dest);
            var strip = PromotionPicker.Bounds(obs.BoardBounds, dest);
            using var image = photo.Clone(strip, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            foreach (char piece in "qnrb")
            {
                var match = PromotionPicker.Find(image, obs with { Move = "c7c8" + piece }, dest);
                Check(match.HasValue && Math.Abs(match.Value.X - 303) < 8 &&
                    Math.Abs(match.Value.Y - 69 - 115 * "qnrb".IndexOf(piece)) < 8,
                    $"Host picker: delta={dx},{dy} {piece} match={match} strip={strip}");
            }
        }
    }

    private static void TestPromotionFlow()
    {
        foreach (bool black in new[] { false, true })
        foreach (bool capture in new[] { false, true })
        foreach (bool flip in new[] { false, true })
        foreach (char piece in "qrbn")
        {
            string fen = black ? "4k3/8/8/8/8/8/1p6/R3K3 b - - 0 1" : "r3k3/1P6/8/8/8/8/8/4K3 w - - 0 1";
            string move = (black ? (capture ? "b2a1" : "b2b1") : (capture ? "b7a8" : "b7b8")) + piece;
            var obs = Observation(fen, move) with { Flipped = flip };
            var (controller, input) = Create();
            if (flip != black)
            {
                controller.SetMode(AutoMoveMode.SemiAuto);
                controller.SetEnabled(true, "test");
                Check(controller.RequestMove(obs, Now), "Promotion key rejected");
            }
            StartClick(controller, obs);
            controller.Tick(obs, Now.AddMilliseconds(300));
            Check(input.Clicks.Count == 2 && controller.IsCompletingInput, $"Missing pawn move {move}");
            var dest = input.Clicks[1];
            input.Picker = new Point(dest.X, dest.Y + (black == flip ? 1 : -1) * "qnrb".IndexOf(piece) * 74);
            controller.Tick(obs with { PositionSettled = false }, Now.AddMilliseconds(405));
            Check(input.Clicks.Count == 2, "One frame triggered picker");
            controller.Tick(obs with { PositionSettled = false }, Now.AddMilliseconds(480));
            controller.Tick(obs, Now.AddMilliseconds(590));
            Check(input.Clicks.Count == 3 && input.Clicks[2] == input.Picker, $"Picker click wrong or repeated {move}");
            controller.Tick(obs with { Fen = Predict(fen, move)! }, Now.AddMilliseconds(650));
            Check(!controller.HasPendingInput && controller.Enabled, $"Failed to confirm {move}");
        }

        const string start = "8/5K1P/8/2b1p3/4P3/5P2/P1k3P1/2B5 w - - 0 1";
        var sample = Observation(start, "h7h8q");
        var host = Observation("8/2P5/3K4/1B6/P7/8/k7/8 w - - 0 1", "c7c8q");
        bool Menu(string board, AutoMoveObservation pending) =>
            (bool)InvokeApp("IsPromotionMenuFrame", board, pending)!;
        Check(Menu("2Q5/2N5/2RK4/1BB5/P7/8/k7/8", host), "Picker treated as a position");
        Check(Menu("2Q5/2N5/3K4/1BB5/P7/8/k7/8", host), "Partial picker treated as a position");
        Check(!Menu("2Q5/8/3K4/1B6/P7/8/k7/8", host), "Real promotion blocked");
        Check(Menu("4k3/8/8/8/1b6/1r6/1n6/1q2K3", Observation("4k3/8/8/8/8/8/1p6/4K3 b - - 0 1", "b2b1q")),
            "Black picker treated as a position");
        Check(!Menu("1Q2k3/8/1N6/1B6/8/8/8/4K3", Observation("4k3/1P6/1N6/1B6/8/8/8/4K3 w - - 0 1", "b7b8q")),
            "Existing pieces on promotion file blocked legal move");
        {
            var (controller, input) = Create();
            controller.AutoPromote = false;
            int prompts = 0;
            controller.PromotionRequested += _ => prompts++;
            StartClick(controller, host);
            controller.Tick(host, Now.AddMilliseconds(300));
            SetApp("_trackedHwnd", host.Window);
            SetApp("_currentFEN", host.Fen);
            SetApp("_autoMoveController", controller);
            try
            {
                for (int i = 0; i < 12; i++)
                {
                    string result = (string)InvokeApp("ConfirmFenObservation", "2Q5/2N5/2RK4/1BB5/P7/8/k7/8 w - - 0 1")!;
                    Check(result == "" && ReadApp<int>("_pendingFenCandidateCount") == 0,
                        "Repeated picker changed board confirmation state");
                }
            }
            finally
            {
                SetApp("_autoMoveController", null);
                SetApp("_trackedHwnd", IntPtr.Zero);
                SetApp("_currentFEN", "");
            }
            input.Picker = input.Clicks[1];
            controller.Tick(host, Now.AddMilliseconds(420));
            controller.Tick(host, Now.AddMilliseconds(550));
            controller.Tick(host with { Fen = Predict(host.Fen, host.Move)! }, Now.AddSeconds(1));
            Check(input.Clicks.Count == 2 && prompts == 1 && !controller.HasPendingInput &&
                controller.Enabled, "Auto-promote off must wait for manual selection");
        }
        {
            var (controller, input) = Create();
            StartClick(controller, host);
            controller.Tick(host, Now.AddMilliseconds(300));
            input.Picker = input.Clicks[1];
            controller.Tick(host, Now.AddMilliseconds(405));
            controller.Tick(null, Now.AddMilliseconds(435));
            controller.Tick(host, Now.AddMilliseconds(495));
            Check(input.Clicks.Count == 2, "Matched across missing observation");
            controller.Tick(host, Now.AddMilliseconds(570));
            Check(input.Clicks.Count == 3, "Did not recover from missing observation");
        }
        foreach (string scenario in new[] { "auto", "manual", "miss", "wrong", "focus", "geometry", "cursor", "escape", "flicker" })
        {
            var (controller, input) = Create();
            int prompts = 0;
            controller.PromotionRequested += _ => prompts++;
            StartClick(controller, sample);
            controller.Tick(sample, Now.AddMilliseconds(300));
            var confirmed = sample with { Fen = Predict(start, "h7h8q")! };
            if (scenario == "auto") controller.Tick(confirmed, Now.AddMilliseconds(330));
            else
            {
                if (scenario != "manual" && scenario != "miss") input.Picker = input.Clicks[1];
                controller.Tick(sample, Now.AddMilliseconds(415));
                if (scenario == "focus") input.Ready = false;
                if (scenario == "cursor") input.CursorPosition = Point.Empty;
                if (scenario == "flicker") input.Picker = null;
                var next = scenario switch
                {
                    "wrong" => sample with { Fen = Predict(start, "h7h8n")! },
                    "geometry" => sample with { Flipped = true },
                    _ => sample
                };
                controller.Tick(next, Now.AddMilliseconds(500), scenario == "escape");
                controller.Tick(sample, Now.AddMilliseconds(2500));
                if (scenario == "manual")
                {
                    Check(prompts == 1, "Unknown theme needs manual prompt");
                    controller.Tick(confirmed, Now.AddSeconds(4));
                }
                else controller.Tick(sample, Now.AddSeconds(13));
            }
            Check(input.Clicks.Count == 2 && !controller.HasPendingInput && controller.Enabled == (scenario is "auto" or "manual"),
                "Unsafe promotion fallback: " + scenario);
        }
        foreach (string illegal in new[] { "h7h8x", "h7h8", "h7g8q", "h7h8qq", "h7h6q" })
        {
            var (controller, input) = Create();
            StartClick(controller, sample with { Move = illegal });
            Check(input.Clicks.Count == 0, $"Invalid promotion {illegal} accepted");
        }
    }

    private static void TestPromotionImages()
    {
        foreach (bool black in new[] { false, true })
        foreach (bool flip in new[] { false, true })
        foreach (int side in new[] { 611, 920, 1080 })
        foreach (bool horizontal in new[] { false, true })
        foreach (string order in new[] { "qnrb", "qrbn" })
        foreach (int scale in new[] { 75, 90, 100 })
        {
            var obs = Observation(move: black ? "a2a1q" : "h7h8q") with
            { BoardBounds = new Rectangle(-900, 70, side, side), Flipped = flip };
            AutoMoveController.TryGetPoints(obs, out _, out var dest);
            var strip = PromotionPicker.Bounds(obs.BoardBounds, dest, horizontal);
            using var image = new Bitmap(strip.Width, strip.Height);
            using var g = Graphics.FromImage(image);
            g.Clear(Color.FromArgb(78, 60, 35));
            Check(PromotionPicker.Find(image, obs, dest, horizontal) == null, "Blank picker accepted");
            for (int i = 0; i < 4; i++)
            {
                int row = black == flip ? i : 3 - i;
                string name = $"ChessKit.Assets.AnalysisBoardPieces.{(black ? 'b' : 'w')}{char.ToUpperInvariant(order[i])}.png";
                using var stream = typeof(OverlayForm).Assembly.GetManifestResourceStream(name)!;
                using var icon = new Bitmap(stream);
                var cell = horizontal ? new Rectangle(row * image.Width / 4, 0, image.Width / 4, image.Height)
                    : new Rectangle(0, row * image.Height / 4, image.Width, image.Height / 4);
                g.FillEllipse(i == 0 && !horizontal ? Brushes.OliveDrab : Brushes.WhiteSmoke, cell);
                cell.Inflate(-cell.Width * (100 - scale) / 200, -cell.Height * (100 - scale) / 200);
                g.DrawImage(icon, cell);
                if (i == 2) Check(PromotionPicker.Find(image, obs, dest, horizontal) == null, "Partial menu accepted");
            }
            foreach (char piece in order)
            {
                int row = black == flip ? order.IndexOf(piece) : 3 - order.IndexOf(piece);
                var chosen = PromotionPicker.Find(image, obs with { Move = obs.Move[..4] + piece }, dest, horizontal);
                var expected = horizontal ? new Point(strip.Left + (int)((row + .5) * strip.Width / 4), strip.Top + strip.Height / 2)
                    : new Point(dest.X, strip.Top + (int)((row + .5) * strip.Height / 4));
                Check(chosen == expected, $"Cannot match picker {black}/{flip}/{side}/{horizontal}/{order}/{scale}/{piece}: {chosen}");
            }
        }
    }

    private static void TestPacing()
    {
        var obs = Observation();
        var settings = new AutoMoveTiming(Adaptive: true, EasyMs: 200, ComplexMs: 1400);
        var scorer = App.GetMethod("ScorePosition", BindingFlags.NonPublic | BindingFlags.Static)!;
        int Score(params MoveVariation[] lines) =>
            ((ValueTuple<int, bool, bool, double, bool, int>)scorer.Invoke(null, [Start, lines, false])!).Item1;
        int easy = Score(new MoveVariation { Moves = ["e2e4"] }, new MoveVariation { Moves = ["d2d4"] });
        int complex = Score(new MoveVariation { Moves = ["g1f3", "e7e5", "f3e5"], Score = 2.5 },
            new MoveVariation { Moves = ["e2e4"], Score = .1 });
        Check(settings.DelayFor(complex) > settings.DelayFor(easy), "Engine complexity not reflected by delay");
        Check(new AutoMoveTiming().DelayFor(100) == 0, "Default timing adds delay");
        Check(new AutoMoveTiming(true, -10, true, 7000, 0, 5000).Normalized() ==
            new AutoMoveTiming(true, 75, true, 2000, 2000, 500), "Bad timing bounds");
        var varied = settings with { VariationMs = 100 };
        for (int score = 0; score <= 100; score++)
        {
            int value = varied.DelayFor(score);
            Check(value is >= 200 and <= 1400 && Math.Abs(value - settings.DelayFor(score)) <= 100, "Delay outside limits");
        }
        foreach (int score in new[] { 0, 50, 100 })
        {
            var (controller, input) = Create();
            controller.SetTiming(settings);
            controller.Tick(obs with { Complexity = score }, Now);
            int deadline = 180 + 200 + 12 * score;
            controller.Tick(obs with { Complexity = 100 - score }, Now.AddMilliseconds(deadline - 1));
            Check(input.Clicks.Count == 0, "Early adaptive move");
            controller.Tick(obs, Now.AddMilliseconds(deadline));
            Check(input.Clicks.Count == 1, "Adaptive deadline changed on refinement");
        }
        foreach (bool semi in new[] { false, true })
        foreach (string scenario in new[] { "ok", "escape", "interrupt", "resize", "other" })
        {
            var (controller, input) = Create();
            controller.SetTiming(new AutoMoveTiming(true, 200, semi));
            if (semi)
            {
                controller.SetMode(AutoMoveMode.SemiAuto);
                controller.SetEnabled(true, "test");
                Check(controller.RequestMove(obs, Now), "Smooth semi rejected");
            }
            StartClick(controller, obs);
            controller.Tick(obs, Now.AddMilliseconds(300));
            Check(input.Travel.Count == 1 && input.Clicks.Count == 0, "Smooth pointer skipped first leg");
            if (scenario == "interrupt") input.CursorPosition = new Point(-500, 300);
            controller.Tick(scenario == "other" ? obs with { Fen = Predict(Start, "e2e4")! } : obs,
                Now.AddMilliseconds(400), scenario == "escape");
            if (scenario is "interrupt" or "escape" or "other")
            {
                Check(input.Clicks.Count == 0, "Interrupted travel clicked");
                continue;
            }
            controller.Tick(obs, Now.AddMilliseconds(500));
            controller.Tick(obs, Now.AddMilliseconds(600));
            controller.Tick(scenario == "resize" ? obs with { BoardBounds = Rectangle.Empty } : obs, Now.AddMilliseconds(700));
            Check(input.Travel.Count == 2 && input.Clicks.Count == (scenario == "ok" ? 2 : 1), "Destination travel guards failed");
        }
    }

    private static void TestTimingSettings(string? preview)
    {
        using var form = new SettingsToolbarForm();
        _ = form.Handle;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(SettingsToolbarForm);
        object? Call(string name, params object[] values) => type.GetMethod(name, flags)!.Invoke(form, values);
        void Set(string name, object value) => type.GetField(name, flags)!.SetValue(form, value);
        int Number(string name) => (int)type.GetField(name, flags)!.GetValue(form)!;
        type.GetField("_appSettingsManager", flags)!.SetValue(form, null);
        Set("_autoMoveMode", AutoMoveMode.FullAuto);
        Set("_autoTiming", new AutoMoveTiming());
        Set("_isExpanded", true);
        Set("_panelScale", 1f); // This fixture dispatches in logical pixels; --panel-screens varies DPI.
        Set("_isDockedToWindow", true);
        Set("_dockedContentOffsetX", 8);
        Set("_toolbarRect", new Rectangle(10, 10, 864, 400));
        Call("ResizeToolbarForCurrentDpi");
        object[] Rows() => ((System.Collections.IEnumerable)Call("PanelRows")!).Cast<object>().ToArray();
        T Read<T>(object row, string name) => (T)row.GetType().GetProperty(name)!.GetValue(row)!;
        object Row(string key) => Rows().Single(r => Read<string>(r, "Key") == key);
        void Dispatch(int message, Point p)
        {
            var msg = Message.Create(form.Handle, message, IntPtr.Zero, (IntPtr)((p.Y << 16) | (p.X & 65535)));
            Call("WndProc", msg);
        }
        void Click(Rectangle target, bool tab = false, double fraction = .5)
        {
            var pt = new Point(target.Left + (int)(target.Width * fraction) + Number("_dockedContentOffsetX"),
                target.Top + target.Height / 2 - (tab ? 0 : Number("_expandedScrollOffset")));
            Dispatch(0x0201, pt);
            Dispatch(0x0202, pt);
        }
        void Choose(string key, double fraction = .5) => Click((Rectangle)Call("ControlBounds", Row(key))!, false, fraction);
        int tabs = ((Array)type.GetField("SettingsTabs", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!).Length;
        void Tab(int index)
        {
            Click((Rectangle)Call("TabBounds", index)!, true);
            Check(Number("_settingsTab") == index, "Failed tab " + index);
        }
        void Render(string suffix, int dpi = 96)
        {
            using var image = new Bitmap(form.Width,form.Height);
            image.SetResolution(dpi,dpi);
            using var g = Graphics.FromImage(image);
            g.Clear(form.BackColor);
            Call("OnPaint", new PaintEventArgs(g, form.ClientRectangle));
            int buttonRight = 0;
            foreach (object button in (System.Collections.IEnumerable)type.GetField("_buttons",flags)!.GetValue(form)!)
            {
                var buttonBox = Read<Rectangle>(button,"Bounds");
                Check(buttonBox.Left >= buttonRight && buttonBox.Right <= image.Width, "Overlapping toolbar buttons");
                buttonRight = buttonBox.Right;
            }
            foreach (string field in new[] { "_dotHitRect", "_signalBarsHitRect", "_freeChipHitRect", "_freeReadMoreHitRect" })
            {
                var rect = (Rectangle)type.GetField(field,flags)!.GetValue(form)!;
                Check(rect.IsEmpty || rect.Left >= buttonRight, "Toolbar metrics overlap: " + field);
            }
            var used = new List<Rectangle>();
            foreach (object row in Rows())
            {
                var bounds = Read<Rectangle>(row,"Bounds");
                Check(bounds.Left >= 0 && bounds.Right <= form.ClientSize.Width - 2*Number("_dockedContentOffsetX")
                    && !used.Any(b => b.IntersectsWith(bounds)), "Overlapping controls: " + Read<string>(row,"Key"));
                used.Add(bounds);
                if (!Read<bool>(row,"Enabled")) continue;
                var area = (Rectangle)Call("ControlBounds",row)!;
                Check(bounds.Contains(area), "Control outside row");
                var fontLabel = (Font)type.GetField("_labelFont",flags)!.GetValue(form)!;
                var label = Read<string>(row,"Label");
                int labelSpace = area.X == bounds.X ? area.Width - 30 : area.Left - bounds.Left - 5;
                Check(g.MeasureString(label,fontLabel).Width <= labelSpace+1, $"Clipped label: {label}, width={form.Width}");
                if (Read<string[]>(row,"Options") is { } options)
                {
                    using var font = new Font("Segoe UI Semibold",12.5f,FontStyle.Regular,GraphicsUnit.Pixel);
                    for (int i=0; i<options.Length; i++)
                    {
                        var segment = (Rectangle)Call("Segment",row,i)!;
                        Check(g.MeasureString(options[i],font).Width <= segment.Width+2,
                            $"Clipped option {options[i]} in {segment} at {form.Width}");
                    }
                }
            }
            if (preview != null)
                image.Save(preview+"-"+suffix+".png", System.Drawing.Imaging.ImageFormat.Png);
        }
        Tab(8);
        int capture = PerformanceBudget.Capture;
        Call("UpdateSliderValue","DxgiRate",int.MaxValue / 2);
        Check(PerformanceBudget.Capture == 100,"Capture slider did not reach settings");
        PerformanceBudget.Capture = capture;
        Tab(6);
        int volume = PlayAudio.Options.SoundLevel;
        Call("UpdateSliderValue","Volume",0);
        Check(PlayAudio.Options.SoundLevel == 0,"Volume slider did not reach settings");
        PlayAudio.Options.SoundLevel = volume;
        Tab(2);
        Render("auto");
        Check(form.AutoPromote, "Missing default");
        bool? changed = null;
        form.SettingChanged += (key, value) => { if (key == "AutoPromote") changed = (bool)value; };
        Choose("AutoPromote");
        Check(!form.AutoPromote && changed == false, "Auto-promote toggle not wired");
        Choose("autoPointer", .8);
        Choose("autoDelay");
        foreach (var label in new[] { "Travel (ms)", "Easy (ms)", "Complex (ms)", "Variation (ms)" })
            Click((Rectangle)Call("SliderTrack",Row(label))!, false,.6);
        var timing = form.GetAutoMoveTiming();
        Check(timing.Smooth && timing.Adaptive && timing.VariationMs > 0 && timing.ComplexMs > timing.EasyMs, "Timing settings not applied");
        var original = new AppSettings { AutoMoveSmooth = timing.Smooth, AutoMoveTravelMs = timing.TravelMs,
            AutoMoveAdaptive = timing.Adaptive, AutoMoveEasyMs = timing.EasyMs,
            AutoMoveComplexMs = timing.ComplexMs, AutoMoveVariationMs = timing.VariationMs, AutoPromote = form.AutoPromote };
        const BindingFlags stat = BindingFlags.NonPublic | BindingFlags.Static;
        var ini = typeof(AppSettingsManager).GetMethod("SerializeIni", stat)!.Invoke(null, [original]);
        var loaded = (AppSettings)typeof(AppSettingsManager).GetMethod("DeserializeIni", stat)!.Invoke(null, [ini])!;
        Check(!loaded.AutoPromote && timing == new AutoMoveTiming(loaded.AutoMoveSmooth, loaded.AutoMoveTravelMs,
            loaded.AutoMoveAdaptive, loaded.AutoMoveEasyMs, loaded.AutoMoveComplexMs, loaded.AutoMoveVariationMs),
            "Auto Move settings did not survive INI roundtrip");
        Choose("AutoPromote");
        Render("timing");
        Choose("AutoMode",.8);
        Check(form.GetAutoMoveMode() == AutoMoveMode.SemiAuto, "Semi mode");
        Choose("autoDelay");
        Check(form.GetAutoMoveTiming().Adaptive, "Disabled switch reacted");
        Render("semi");
        Tab(0);
        Choose("LimitElo");
        Render("engine");
        Set("_selectedEngineName", "HumanUciEngine");
        Choose("SpecMode",.9);
        Check(form.GetSpeculativeAnalysisMode() == SpeculativeAnalysisMode.Aggressive, "Prefetch choice");
        Tab(1);
        Choose("Coach");
        Check(form.GetCoachModeEnabled(), "Coach toggle");
        Render("coach");
        Choose("Coach");
        Choose("Mode",.5);
        Check(form.GetMoveDisplayMode() == MoveDisplayMode.Pixels, "Pixel choice");
        for (int i=0;i<tabs;i++)
        {
            Tab(i);
            Set("_expandedScrollOffset",0);
            foreach (int width in new[] { 864, 740, 590, 445 })
            {
                form.ClientSize = new Size(width,400);
                int height = (int)Call("GetExpandedToolbarHeight")!;
                form.ClientSize = new Size(width, height);
                Render($"tab{i}-{width}", width == 740 ? 192 : 96);
            }
            form.ClientSize = new Size(570,245);
            Call("ScrollExpandedContent", 1000);
            Render($"scroll{i}");
            Check(Number("_expandedScrollOffset") > 0, "Scroll unavailable");
        }
        Tab(2);
        Check(Number("_expandedScrollOffset") == 0, "Tab retained scroll");
        if (preview != null)
        {
            BuildLimits.SetLicensedAccessor(() => true);
            try
            {
                Set("_isFreeLimited", false);
                Set("_isDockedToWindow", false);
                Set("_dockedContentOffsetX", 0);
                Set("_autoMoveMode", AutoMoveMode.FullAuto);
                Set("_autoTiming", new AutoMoveTiming());
                Set("_lastLatencyMs", 42L);
                Set("_signalBars", 5);
                for (int i=0;i<tabs;i++)
                {
                    Tab(i);
                    form.ClientSize = new Size(848, (int)Call("GetExpandedToolbarHeight")!);
                    Render($"licensed{i}",144);
                }
            }
            finally { BuildLimits.SetLicensedAccessor(() => false); }
        }
        Console.WriteLine($"PASS: {tabs} tabs, docked clicks, slider changes, saved settings and scroll");
    }
}
