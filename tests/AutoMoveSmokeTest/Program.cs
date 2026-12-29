using System.Reflection;
using System.Runtime.InteropServices;
using ChessKit;

internal static partial class Program
{
    private const string Start = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
    private static readonly DateTime Now = new(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Type App = typeof(OverlayForm).Assembly.GetType("Program")!;
    private static int _checks;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.FirstOrDefault() == "--display")
        {
            TestDisplay(args[1]);
            Console.WriteLine($"PASS: {_checks} toolbar and HUD checks");
            return;
        }
        if (args.FirstOrDefault() == "--game")
        {
            TestGameReview(args[1]);
            Console.WriteLine($"PASS: {_checks} game review checks");
            return;
        }
        if (args.FirstOrDefault()=="--styles")
        {
            TestOverlayStyles(args[1]);
            Console.WriteLine($"PASS: {_checks} style checks");
            return;
        }
        if (args.FirstOrDefault() == "--appearance")
        {
            TestAppearance(args[1]);
            Console.WriteLine($"PASS: {_checks} appearance checks");
            return;
        }
        if (args.FirstOrDefault() == "--toolbar")
        {
            TestToolbarVisuals(args[1]);
            Console.WriteLine($"PASS: {_checks} toolbar and evaluation checks");
            return;
        }
        if (args.FirstOrDefault() == "--coach")
        {
            TestBoardCoach(args[1]);
            Console.WriteLine($"PASS: {_checks} board coach checks");
            return;
        }
        if (args.FirstOrDefault() == "--replay")
        {
            TestBoardReplay(args[1]);
            Console.WriteLine($"PASS: {_checks} internal replay checks");
            return;
        }
        if (args.FirstOrDefault() == "--panel-screens")
        {
            TestPanelScreens(args[1]);
            Console.WriteLine($"PASS: {_checks} responsive settings checks");
            return;
        }
        if (args.FirstOrDefault() == "--panel")
        {
            TestTimingSettings(args[1]);
            Console.WriteLine($"PASS: {_checks} panel checks");
            return;
        }
        if (args.FirstOrDefault() == "--picker")
        {
            TestHostPromotion(args[1]);
            TestPromotionFlow();
            TestPromotionImages();
            Console.WriteLine($"PASS: {_checks} promotion checks");
            return;
        }
        if (args.FirstOrDefault() == "--resample")
        {
            TestReleaseResample(args);
            return;
        }
        if (args.FirstOrDefault() == "--stability")
        {
            TestStability(args);
            return;
        }
        if (args.FirstOrDefault() == "--mixed")
        {
            TestMixed(args);
            return;
        }
        if (args.FirstOrDefault() == "--grid")
        {
            TestGrid(args);
            return;
        }
        TestCoordinates();
        TestMovesAndConfirmation();
        TestInterruptions();
        TestModes();
        TestConfirmationTransitions();
        TestLocalBoardValidation();
        TestSelectionHighlights();
        TestRejectionReasons();
        TestIndependentDisplayModes();
        TestOverlayOrdering();
        TestPrimaryMoveIdentity();
        TestPredictionRules();
        TestTerminalProbe();
        TestExplicitRetriesAndPointerMotion();
        TestInputMetadataCorrections();
        TestSpamAndPrematureBoardChanges();
        TestSourceStagePublication();
        TestExternalCastlingMetadata();
        TestRejectedSuggestions();
        TestThrowingDiagnostics();
        TestPromotionFlow();
        TestPromotionImages();
        TestPacing();
        TestTimingSettings(args.FirstOrDefault());
        var inputType = typeof(OverlayForm).Assembly.GetType("ChessKit.WindowsAutoMoveInput+MouseInputEvent")!;
        Check(Marshal.SizeOf(inputType) == 40, "Win64 INPUT layout is not 40 bytes");
        Console.WriteLine($"PASS: {_checks} auto-move checks (fake input; no mouse events sent)");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }

    private static void TestOverlayOrdering()
    {
        using var form = new OverlayForm();
        form.Region = new Region(Rectangle.Empty);
        var rect = Observation().BoardBounds;
        var list = (List<MoveArrow>)typeof(OverlayForm).GetField("_arrows", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
        int gen = 0;
        foreach (var mode in new[] { MoveDisplayMode.Arrows, MoveDisplayMode.Pixels })
        {
            form.SetMoveDisplayMode(mode);
            List<MoveArrow> old = [new() { FromFile = 4, FromRank = 1, ToFile = 4, ToRank = 3, Strength = 1 }];
            List<MoveArrow> fresh = [new() { FromFile = 4, FromRank = 6, ToFile = 4, ToRank = 4, Strength = 1 }];
            form.ShowMoveArrows(rect, old, ++gen);
            form.HideArrows(++gen, false);
            form.ShowMoveArrows(rect, old, gen - 1);
            Check(list.Count == 0, "Previous generation repainted after hide");
            form.ShowMoveArrows(rect, old, gen);
            Check(list.Count == 0, "Same generation repainted after hide");
            form.ShowMoveArrows(rect, fresh, ++gen);
            form.HideArrows(gen - 1, false);
            Check(list.Single().FromRank == 6, "Late hide removed a newer move");
        }
    }

    private static void TestPrimaryMoveIdentity()
    {
        var same = App.GetMethod("SamePrimaryMove", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<List<MoveArrow>, List<MoveArrow>, bool>>();
        var a = new MoveArrow { FromFile = 4, FromRank = 6, ToFile = 4, ToRank = 7, PromotionPiece = 'q', MovingSide = 'w', Strength = 1 };
        var b = new MoveArrow { FromFile = 4, FromRank = 6, ToFile = 4, ToRank = 7, PromotionPiece = 'q', MovingSide = 'w', Strength = 1, Depth = 12 };
        Check(same([a], [new MoveArrow { Strength = 2 }, b]), "Depth/secondary repaint changed primary");
        b.IsFlipped = true;
        Check(!same([a], [b]), "Flip ignored");
        b.IsFlipped = false;
        b.MovingSide = 'b';
        Check(!same([a], [b]), "Side ignored");
        b.MovingSide = 'w';
        b.PromotionPiece = 'n';
        Check(!same([a], [b]), "Underpromotion ignored");
        b.PromotionPiece = 'q';
        b.ToFile = 5;
        Check(!same([a], [b]), "Changed destination ignored");
    }

    private static void TestPredictionRules()
    {
        var same = App.GetMethod("SameLegalPosition", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<string, string, bool>>();
        const string noCapture = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1";
        const string captureWhite = "4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2";
        const string captureBlack = "4k3/8/8/8/Pp6/8/8/4K3 b - a3 0 2";
        Check(same(noCapture, noCapture.Replace("e3", "-")), "Non-capturable EP caused a miss");
        Check(!same(captureWhite, captureWhite.Replace("d6", "-")), "White EP ignored");
        Check(!same(captureBlack.Replace("a3", "-"), captureBlack), "Black EP ignored");
        Check(!same(Start, Start.Replace("KQkq", "KQ")), "Castling rights ignored");
        Check(!same(Start, Start.Replace(" w ", " b ")), "Wrong turn accepted");
        Check(!same("", ""), "Empty positions accepted");
    }

    private static void TestTerminalProbe()
    {
        var terminal = App.GetMethod("IsTerminalExternalPosition", BindingFlags.NonPublic | BindingFlags.Static)!;
        var turn = App.GetProperty("_inferredSideToMove", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = turn.GetValue(null);
        try
        {
            const string mate = "7k/6Q1/6K1/8/8/8/8/8 b - - 0 1";
            const string stale = "7k/5Q2/6K1/8/8/8/8/8 b - - 0 1";
            turn.SetValue(null, 'b');
            foreach (string fen in new[] { mate, stale, mate })
            {
                object?[] first = [fen, null];
                object?[] repeat = [fen, null];
                Check((bool)terminal.Invoke(null, first)! && (bool)terminal.Invoke(null, repeat)! &&
                    Equals(first[1], repeat[1]), "Terminal probe did not preserve the position outcome");
            }
            turn.SetValue(null, 'w');
            Check(!(bool)terminal.Invoke(null, [Start, null])!, "Starting board inherited a terminal result");
            Check(!(bool)terminal.Invoke(null, [stale.Replace(" b ", " w "), null])!, "Turn change inherited a terminal result");
        }
        finally { turn.SetValue(null, previous); }
    }

    private static void TestThrowingDiagnostics()
    {
        var input = new FakeInput();
        var controller = new AutoMoveController(input, Predict, IsReply, _ => throw new IOException("diagnostic sink unavailable"));
        controller.SetEnabled(true, "test");
        var observation = Observation();
        StartClick(controller, observation);
        Check(controller.PendingObservation != null, "Diagnostic failure lost the selected source");
        controller.Tick(observation, Now.AddMilliseconds(300));
        controller.Tick(Observation(Predict(Start, "e2e4")!, "e7e5"), Now.AddMilliseconds(400));
        Check(input.Clicks.Count == 2 && controller.PendingObservation == null && controller.Enabled,
            "Diagnostic failure stranded or replayed native input");
    }

    private static string? Predict(string fen, string move) => (string?)App.GetMethod("PredictNextAnalysisFen", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [fen, move]);
    private static bool IsReply(string expected, string actual) => App.GetMethod("TryFindLegalTurnPath", BindingFlags.NonPublic | BindingFlags.Static)!
        .Invoke(null, [expected, actual.Split(' ')[0], expected.Split(' ')[1][0], 1]) != null;
    private static AutoMoveObservation Observation(string fen = Start, string move = "e2e4") =>
        new(new IntPtr(123), new Rectangle(-100, 0, 1300, 1000), new Rectangle(-80, 40, 611, 598), fen, move, false, true);
    private static (AutoMoveController Controller, FakeInput Input) Create(bool enabled = true)
    {
        var input = new FakeInput();
        var controller = new AutoMoveController(input, Predict, IsReply, _ => { });
        Check(!controller.Enabled, "Auto move enabled at startup");
        if (enabled) controller.SetEnabled(true, "test");
        return (controller, input);
    }

    private static void StartClick(AutoMoveController controller, AutoMoveObservation observation)
    {
        controller.Tick(observation, Now);
        controller.Tick(observation, Now.AddMilliseconds(200));
    }

    private static void TestCoordinates()
    {
        foreach (bool flipped in new[] { false, true })
        foreach (int size in new[] { 80, 320, 611, 960 })
        for (int file = 0; file < 8; file++)
        for (int rank = 0; rank < 8; rank++)
        {
            var obs = Observation(move: $"{(char)('a' + file)}{rank + 1}{(char)('a' + (7 - file))}{8 - rank}") with
            { Flipped = flipped, BoardBounds = new Rectangle(-250, -70, size, size + 3) };
            Check(AutoMoveController.TryGetPoints(obs, out var source, out var target), "Valid square rejected");
            Check(obs.BoardBounds.Contains(source) && obs.BoardBounds.Contains(target), "Click escaped the board");
            int expectedColumn = flipped ? 7 - file : file;
            int expectedRow = flipped ? rank : 7 - rank;
            Check((source.X - obs.BoardBounds.Left) * 8 / obs.BoardBounds.Width == expectedColumn &&
                (source.Y - obs.BoardBounds.Top) * 8 / obs.BoardBounds.Height == expectedRow, "Flipped/resized square mapping failed");
        }
        foreach (string invalid in new[] { "", "e2e2", "z2e4", "e0e4", "a9a7", "e2e4xx" })
            Check(!AutoMoveController.TryGetPoints(Observation(move: invalid), out _, out _), "Invalid coordinates accepted");
    }

    private static void TestMovesAndConfirmation()
    {
        var obs = Observation();
        var (controller, input) = Create();
        controller.Tick(obs, Now);
        Check(input.Clicks.Count == 0, "Clicked before position settled");
        controller.Tick(obs, Now.AddMilliseconds(200));
        Check(input.Clicks.Count == 1, "Source not clicked exactly once");
        controller.Tick(obs with { CanAct = false }, Now.AddMilliseconds(300));
        Check(input.Clicks.Count == 2, "Selection highlight interrupted destination click");
        for (int ms = 400; ms < 2800; ms += 100) controller.Tick(obs, Now.AddMilliseconds(ms));
        Check(input.Clicks.Count == 2, "Repeated engine updates caused duplicate input");
        string afterWhite = Predict(Start, "e2e4")!;
        var after = Observation(afterWhite, "e7e5") with { CanAct = false };
        controller.Tick(after, Now.AddMilliseconds(2800));
        controller.Tick(after, Now.AddMilliseconds(3100));
        Check(controller.Enabled && input.Clicks.Count == 2, "Played an unselected side");
        controller.Tick(obs, Now.AddMilliseconds(3400));
        controller.Tick(obs, Now.AddMilliseconds(3700));
        Check(input.Clicks.Count == 2, "Stale original result was replayed");

        // A fast opponent reply may already be visible at first confirmation.
        var (both, bothInput) = Create();
        StartClick(both, obs);
        both.Tick(obs, Now.AddMilliseconds(300));
        string afterBlack = Predict(afterWhite, "e7e5")!;
        var next = Observation(afterBlack, "g1f3");
        both.Tick(next, Now.AddMilliseconds(400));
        both.Tick(next, Now.AddMilliseconds(500));
        both.Tick(next, Now.AddMilliseconds(700));
        both.Tick(next, Now.AddMilliseconds(800));
        Check(both.Enabled && bothInput.Clicks.Count == 4, "Failed legal opponent-reply confirmation / next move");

        var (timeout, timeoutInput) = Create();
        StartClick(timeout, obs);
        timeout.Tick(obs, Now.AddMilliseconds(300));
        timeout.Tick(obs, Now.AddSeconds(4));
        timeout.SetEnabled(true, "test re-enable");
        timeout.Tick(obs, Now.AddSeconds(5));
        timeout.Tick(obs, Now.AddSeconds(6));
        Check(timeoutInput.Clicks.Count == 2, "Timed-out move retried after toggling");

        var (illegal, illegalInput) = Create();
        StartClick(illegal, Observation(move: "e2e5"));
        Check(illegal.Enabled && illegalInput.Clicks.Count == 0, "Illegal engine move simulated / disarmed Auto Move");
        var (mate, mateInput) = Create();
        StartClick(mate, Observation("7k/6Q1/5K2/8/8/8/8/8 b - - 0 1", "h8h7") with { Flipped = true });
        Check(mate.Enabled && mateInput.Clicks.Count == 0, "Terminal position received input / disarmed Auto Move");
    }

    private static void TestInterruptions()
    {
        var obs = Observation();
        foreach (var changed in new AutoMoveObservation?[]
        {
            null, obs with { BoardBounds = new Rectangle(0, 0, 320, 320) },
            obs with { WindowBounds = new Rectangle(0, 0, 800, 800) }, obs with { Window = new IntPtr(999) },
            obs with { CaptureGeneration = 1 },
            obs with { Flipped = true }, obs with { Fen = Predict(Start, "d2d4")! }
        })
        {
            var (controller, input) = Create();
            StartClick(controller, obs);
            controller.Tick(changed, Now.AddMilliseconds(300));
            Check(!controller.Enabled && input.Clicks.Count == 1, "Sent destination after board/window changed");
        }
        foreach (int stage in new[] { 0, 1, 2 })
        {
            var (controller, input) = Create();
            controller.Tick(obs, Now);
            if (stage > 0) controller.Tick(obs, Now.AddMilliseconds(200));
            if (stage > 1) controller.Tick(obs, Now.AddMilliseconds(300));
            int clicks = input.Clicks.Count;
            controller.Tick(obs, Now.AddMilliseconds(400), stopRequested: true);
            controller.Tick(obs, Now.AddSeconds(1));
            Check(!controller.Enabled && input.Clicks.Count == clicks, "Escape failed to cancel a stage");
        }
        var (moved, movedInput) = Create();
        StartClick(moved, obs);
        movedInput.CursorPosition = new Point(1, 1);
        moved.Tick(obs, Now.AddMilliseconds(300));
        Check(!moved.Enabled && movedInput.Clicks.Count == 1, "Manual pointer movement ignored");

        var (unfocused, unfocusedInput) = Create();
        unfocusedInput.Ready = false;
        StartClick(unfocused, obs);
        Check(unfocused.Enabled && unfocusedInput.Clicks.Count == 0, "Unfocused board received input");
        unfocusedInput.Ready = true;
        unfocused.Tick(obs, Now.AddMilliseconds(400));
        unfocused.Tick(obs, Now.AddMilliseconds(600));
        unfocusedInput.Ready = false;
        unfocused.Tick(obs, Now.AddMilliseconds(700));
        Check(!unfocused.Enabled && unfocusedInput.Clicks.Count == 1, "Focus loss during move ignored");

        var (stalled, stalledInput) = Create();
        StartClick(stalled, obs);
        stalled.Tick(obs, Now.AddSeconds(2));
        Check(!stalled.Enabled && stalledInput.Clicks.Count == 1, "Late UI callback executed stale destination");

        var (reset, resetInput) = Create();
        StartClick(reset, obs);
        reset.Tick(obs, Now.AddMilliseconds(300));
        reset.Tick(Observation("4k3/8/8/8/8/8/8/4K3 w - - 0 1", "e1d1"), Now.AddMilliseconds(400));
        Check(resetInput.Clicks.Count == 2, "Unconfirmed board triggered more input");
        reset.Tick(Observation("4k3/8/8/8/8/8/8/4K3 w - - 0 1", "e1d1"), Now.AddSeconds(4));
        Check(!reset.Enabled && resetInput.Clicks.Count == 2, "Unrelated/new-game board accepted as confirmation");

        var (failure, failureInput) = Create();
        StartClick(failure, obs);
        failureInput.FailClick = true;
        failure.Tick(obs, Now.AddMilliseconds(300));
        failure.Tick(obs, Now.AddMilliseconds(500));
        Check(!failure.Enabled && failureInput.Clicks.Count == 1, "Failed click was retried");
    }

    private static void TestModes()
    {
        string afterWhite = Predict(Start, "e2e4")!;
        var white = Observation();
        var black = Observation(afterWhite, "e7e5");
        foreach (bool flipped in new[] { false, true })
        foreach (bool blackTurn in new[] { false, true })
        {
            var obs = (blackTurn ? black : white) with { Flipped = flipped };
            var (full, input) = Create();
            StartClick(full, obs);
            full.Tick(obs, Now.AddMilliseconds(300));
            Check(input.Clicks.Count == (blackTurn == flipped ? 2 : 0), "Full Auto played top side / skipped bottom side");
        }

        var (semi, semiInput) = Create(false);
        semi.SetMode(AutoMoveMode.SemiAuto);
        Check(!semi.RequestMove(white, Now), "Disabled Semi Auto accepted key");
        semi.SetEnabled(true, "test");
        StartClick(semi, white);
        Check(semiInput.Clicks.Count == 0, "Semi Auto clicked without key");
        Check(!semi.RequestMove(white with { CanAct = false }, Now), "Unready key was queued");
        semiInput.Ready = false;
        Check(!semi.RequestMove(white, Now), "Unfocused key was queued");
        semiInput.Ready = true;
        Check(semi.RequestMove(white, Now), "Ready key rejected");
        Check(!semi.RequestMove(white, Now.AddMilliseconds(10)), "Repeated key queued another move");
        StartClick(semi, white);
        semi.Tick(white, Now.AddMilliseconds(300));
        Check(!semi.RequestMove(white, Now.AddMilliseconds(350)), "In-flight key accepted");
        semi.Tick(black, Now.AddMilliseconds(400));
        semi.Tick(black, Now.AddMilliseconds(500));
        semi.Tick(black, Now.AddMilliseconds(800));
        Check(semiInput.Clicks.Count == 2, "Key automatically carried over to next side");
        Check(semi.RequestMove(black, Now.AddMilliseconds(900)), "Semi Auto rejected the other side");
        semi.Tick(black, Now.AddMilliseconds(900));
        semi.Tick(black, Now.AddMilliseconds(1100));
        semi.Tick(black, Now.AddMilliseconds(1200));
        Check(semiInput.Clicks.Count == 4, "Semi Auto failed to play other side once");

        foreach (var changed in new AutoMoveObservation?[] { null, black,
            white with { Flipped = true }, white with { BoardBounds = new Rectangle(0, 0, 800, 800) },
            white with { CanAct = false }, white with { Window = new IntPtr(456) } })
        {
            var (cancel, input) = Create(false);
            cancel.SetMode(AutoMoveMode.SemiAuto);
            cancel.SetEnabled(true, "test");
            cancel.RequestMove(white, Now);
            cancel.Tick(changed, Now.AddMilliseconds(20));
            StartClick(cancel, white);
            Check(input.Clicks.Count == 0, "Cancelled key executed later on restored board");
        }
        var (expired, expiredInput) = Create(false);
        expired.SetMode(AutoMoveMode.SemiAuto);
        expired.SetEnabled(true, "test");
        expired.RequestMove(white, Now);
        expired.Tick(white, Now.AddSeconds(1));
        expired.Tick(white, Now.AddSeconds(2));
        Check(expiredInput.Clicks.Count == 0, "Stale semi-auto key executed after UI stall");

        var (switching, switchInput) = Create(false);
        switching.SetMode(AutoMoveMode.SemiAuto);
        switching.SetEnabled(true, "test");
        switching.RequestMove(white, Now);
        switching.SetMode(AutoMoveMode.FullAuto);
        StartClick(switching, white);
        Check(!switching.Enabled && switchInput.Clicks.Count == 0, "Changing mode armed automatic play");
    }

    private static void TestConfirmationTransitions()
    {
        var obs = Observation();
        var (controller, input) = Create();
        StartClick(controller, obs);
        controller.Tick(obs, Now.AddMilliseconds(300));
        controller.Tick(obs with { Fen = Start.Replace(" w KQkq -", " b - -"), CanAct = false }, Now.AddMilliseconds(325));
        Check(controller.Enabled && input.Clicks.Count == 2, "Same pieces with corrected turn/rights falsely stopped Auto Move");
        string expected = Predict(Start, "e2e4")!;
        var after = Observation(expected, "e7e5") with { CanAct = false };
        controller.Tick(after, Now.AddMilliseconds(350));
        controller.Tick(after, Now.AddMilliseconds(400));
        Check(controller.Enabled && input.Clicks.Count == 2, "Expected move not confirmed after metadata correction");
        var (transient, transientInput) = Create();
        StartClick(transient, obs);
        transient.Tick(obs, Now.AddMilliseconds(300));
        string unrelated = "4k3/8/8/8/8/8/8/4K3 b - - 0 1";
        transient.Tick(Observation(unrelated, "") with { CanAct = false, PositionSettled = false }, Now.AddMilliseconds(325));
        Check(transient.Enabled && transientInput.Clicks.Count == 2, "Transient animation stopped Auto Move");
        transient.Tick(after with { PositionSettled = false }, Now.AddMilliseconds(350));
        transient.Tick(after, Now.AddMilliseconds(450));
        string reply = Predict(expected, "e7e5")!;
        var next = Observation(reply, "g1f3");
        transient.Tick(next, Now.AddMilliseconds(500));
        transient.Tick(next, Now.AddMilliseconds(700));
        transient.Tick(next, Now.AddMilliseconds(900));
        transient.Tick(next, Now.AddMilliseconds(1000));
        Check(transient.Enabled && transientInput.Clicks.Count == 4, "Auto Move failed to continue after transient confirmation");

        var (wrongTurn, wrongTurnInput) = Create();
        StartClick(wrongTurn, obs);
        wrongTurn.Tick(obs, Now.AddMilliseconds(300));
        var incorrectTurn = Observation(expected.Replace(" b ", " w "), "d2d4");
        wrongTurn.Tick(incorrectTurn, Now.AddMilliseconds(350));
        wrongTurn.Tick(incorrectTurn, Now.AddMilliseconds(550));
        wrongTurn.Tick(incorrectTurn, Now.AddMilliseconds(750));
        Check(wrongTurnInput.Clicks.Count == 2, "Confirmation accepted stale side and played twice");
        wrongTurn.Tick(after, Now.AddMilliseconds(850));
        wrongTurn.Tick(next, Now.AddMilliseconds(900));
        wrongTurn.Tick(next, Now.AddMilliseconds(1100));
        Check(wrongTurn.Enabled && wrongTurnInput.Clicks.Count == 3, "Corrected side did not release confirmation hold");

        var (unconfirmed, unconfirmedInput) = Create();
        StartClick(unconfirmed, obs);
        unconfirmed.Tick(obs, Now.AddMilliseconds(300));
        unconfirmed.Tick(after with { PositionSettled = false }, Now.AddSeconds(4));
        unconfirmed.Tick(after, Now.AddSeconds(5));
        Check(!unconfirmed.Enabled && unconfirmedInput.Clicks.Count == 2, "Unsettled observations kept a sent move alive forever");
        var (captureLost, captureInput) = Create();
        StartClick(captureLost, obs);
        captureLost.Tick(obs, Now.AddMilliseconds(300));
        captureLost.Tick(after with { CaptureGeneration = 1 }, Now.AddMilliseconds(400));
        captureLost.Tick(Observation(reply, "g1f3") with { CaptureGeneration = 1 }, Now.AddMilliseconds(600));
        Check(!captureLost.Enabled && captureInput.Clicks.Count == 2, "Capture outage resumed automatic input without re-arming");
    }

    private static void TestLocalBoardValidation()
    {
        var validation = new AutoMoveBoardValidation();
        var obs = Observation();
        long tick = 10000;
        void Observe(int changed = 0) => validation.Observe(obs.Window, obs.BoardBounds, obs.Fen,
            changed, obs.CaptureGeneration, 3, tick);
        bool Current(AutoMoveObservation sample, long time, int token = 3) => validation.IsCurrent(
            sample.Window, sample.BoardBounds, sample.Fen, sample.CaptureGeneration, token, time);

        Check(!Current(obs, tick), "Board ready before any local validation");
        // Static positions need no new server responses, but local captures keep validating them.
        for (int i = 0; i < 200; i++, tick += 100)
        {
            Observe();
            Check(Current(obs, tick + 99), "Static board lost readiness despite fresh local checks");
        }
        Observe();
        Check(Current(obs, tick + 1500), "Freshness boundary rejected");
        Check(!Current(obs, tick + 1501), "Stopped local capture retained readiness");
        Check(!Current(obs, tick - 1), "Future sample accepted");
        Check(!Current(obs with { Window = new IntPtr(456) }, tick), "Other window accepted");
        Check(!Current(obs with { BoardBounds = new Rectangle(0, 0, 800, 800) }, tick), "Resized board accepted");
        Check(!Current(obs with { Fen = Predict(Start, "e2e4")! }, tick), "Different pieces accepted");
        Check(!Current(obs with { CaptureGeneration = 1 }, tick), "Capture outage ignored");
        Check(!Current(obs, tick, 4), "Invalidated output accepted");
        Check(Current(obs with { Fen = Start.Replace("0 1", "4 5") }, tick), "Move counters invalidated a matching board");
        Observe(2);
        Check(!Current(obs, tick), "Changed board retained local validation");
        Observe();
        validation.Reset();
        Check(!Current(obs, tick), "Reset retained local validation");
    }

    private static void TestSelectionHighlights()
    {
        var obs = Observation();
        var validation = new AutoMoveBoardValidation();
        var (controller, input) = Create(false);
        controller.SetMode(AutoMoveMode.SemiAuto);
        controller.SetEnabled(true, "test");
        long tick = 10000;
        input.Readiness = sample => controller.IsCompletingInput || validation.IsCurrent(
            sample.Window, sample.BoardBounds, sample.Fen, sample.CaptureGeneration, 1, tick);
        Check(!controller.RequestMove(obs, Now), "Source accepted before a fresh local board check");
        validation.Observe(obs.Window, obs.BoardBounds, obs.Fen, 0, obs.CaptureGeneration, 1, tick);
        Check(controller.RequestMove(obs, Now), "Ready locally validated key rejected");
        StartClick(controller, obs);
        Check(controller.IsCompletingInput && input.Clicks.Count == 1, "Source click stage missing");
        validation.Observe(obs.Window, obs.BoardBounds, obs.Fen, 2, obs.CaptureGeneration, 1, ++tick);
        controller.Tick(obs with { CanAct = false, PositionSettled = false }, Now.AddMilliseconds(300));
        Check(input.Clicks.Count == 2 && !controller.IsCompletingInput,
            "Own selection highlights incorrectly blocked destination");
        Check(!input.IsReady(obs), "Selection exception survived the input sequence");
        controller.Tick(Observation(Predict(Start, "e2e4")!, "e7e5") with { CanAct = false }, Now.AddMilliseconds(400));
        Check(!controller.RequestMove(obs, Now.AddMilliseconds(500)), "Board was retried without fresh local validation");
        Check(input.Clicks.Count == 2, "Extra click after completed selection sequence");
    }

    private static void TestRejectionReasons()
    {
        var obs = Observation();
        var (controller, input) = Create(false);
        controller.SetMode(AutoMoveMode.SemiAuto);
        Check(!controller.RequestMove(obs, Now, out var reason) && reason.Contains("not enabled"), "Disabled rejection reason missing");
        controller.SetEnabled(true, "test");
        Check(!controller.RequestMove(null, Now, out reason) && reason.Contains("No active"), "Missing board reason missing");
        Check(!controller.RequestMove(obs with { CanAct = false }, Now, out reason) && reason.Contains("not ready"), "Unready reason missing");
        input.Ready = false;
        Check(!controller.RequestMove(obs, Now, out reason) && reason.Contains("focus"), "Input rejection reason missing");
        input.Ready = true;
        Check(controller.RequestMove(obs, Now, out reason) && reason == "", "Accepted request retained an error");
        Check(!controller.RequestMove(obs, Now, out reason) && reason.Contains("pending"), "Duplicate rejection reason missing");
        StartClick(controller, obs);
        controller.Tick(obs, Now.AddMilliseconds(300));
        controller.Tick(Observation(Predict(Start, "e2e4")!, "e7e5"), Now.AddMilliseconds(400));
        Check(controller.RequestMove(obs, Now.AddMilliseconds(500), out reason) && reason == "",
            "Fresh explicit key did not allow the same position");
        Check(input.Clicks.Count == 2, "Rejected key caused input");
    }

    private static void TestIndependentDisplayModes()
    {
        using var overlay = new OverlayForm();
        overlay.Region = new Region(Rectangle.Empty);
        int generation = 0;
        foreach (var autoMode in Enum.GetValues<AutoMoveMode>())
        foreach (var displayMode in Enum.GetValues<MoveDisplayMode>())
        {
            overlay.SetMoveDisplayMode(displayMode);
            overlay.ShowMoveArrows(Observation().BoardBounds,
                [new MoveArrow { FromFile = 4, FromRank = 1, ToFile = 4, ToRank = 3, Strength = 1, Depth = 12 }], ++generation);
            var best = ((List<MoveArrow>)typeof(OverlayForm).GetField("_arrows", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(overlay)!).Single();
            var observation = Observation(move: $"{(char)('a' + best.FromFile)}{best.FromRank + 1}{(char)('a' + best.ToFile)}{best.ToRank + 1}");
            var (controller, input) = Create(false);
            controller.SetMode(autoMode);
            controller.SetEnabled(true, "test");
            if (autoMode == AutoMoveMode.SemiAuto)
                Check(controller.RequestMove(observation, Now), "Display mode rejected Semi Auto");
            StartClick(controller, observation);
            // A visual switch in flight must not discard the pending move.
            overlay.SetMoveDisplayMode(displayMode == MoveDisplayMode.None ? MoveDisplayMode.Arrows : MoveDisplayMode.None);
            controller.Tick(observation, Now.AddMilliseconds(300));
            Check(input.Clicks.Count == 2 && controller.Enabled, $"{autoMode} failed with display {displayMode}");
            controller.Tick(Observation(Predict(Start, "e2e4")!, "e7e5"), Now.AddMilliseconds(400));
            Check(controller.Enabled && input.Clicks.Count == 2, "Visual switch interfered with move confirmation");
        }
        overlay.Hide();
    }

    private static void TestExplicitRetriesAndPointerMotion()
    {
        var obs = Observation();
        foreach (int failureStage in new[] { 0, 1, 2 })
        {
            var (controller, input) = Create(false);
            var failures = new List<string>();
            controller.MoveFailed += failures.Add;
            controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "test");
            Check(controller.RequestMove(obs, Now), "Initial Semi Auto press rejected");
            input.FailClick = failureStage == 0;
            StartClick(controller, obs);
            input.FailClick = failureStage == 1;
            if (failureStage != 0) controller.Tick(obs, Now.AddMilliseconds(300));
            if (failureStage == 2)
            {
                Check(!controller.RequestMove(obs, Now.AddMilliseconds(400), out string reason) && reason.Contains("confirmation"),
                    "In-flight move allowed a duplicate retry");
                controller.Tick(obs, Now.AddSeconds(4));
            }
            input.FailClick = false;
            int previousClicks = input.Clicks.Count;
            Check(controller.Enabled && failures.Count == 1, "Recoverable Semi Auto failure disarmed the key / lacked feedback");
            for (int i = 5; i < 9; i++) controller.Tick(obs, Now.AddSeconds(i));
            Check(input.Clicks.Count == previousClicks, "Failed move retried without a fresh key press");
            Check(controller.RequestMove(obs, Now.AddSeconds(9)), "Same-position retry was blocked after failure");
            controller.Tick(obs, Now.AddSeconds(9));
            controller.Tick(obs, Now.AddMilliseconds(9200));
            controller.Tick(obs, Now.AddMilliseconds(9300));
            Check(input.Clicks.Count == previousClicks + 2, "Explicit retry did not send exactly one sequence");
        }

        foreach (bool semi in new[] { false, true })
        {
            var (controller, input) = Create(false);
            if (semi) controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "test");
            if (semi) controller.RequestMove(obs, Now);
            controller.Tick(obs, Now);
            input.CursorPosition = new Point(20, 20);
            controller.Tick(obs, Now.AddMilliseconds(100));
            input.CursorPosition = new Point(40, 40);
            controller.Tick(obs, Now.AddMilliseconds(200));
            Check(input.Clicks.Count == 0, "Clicked while the user was actively moving the pointer");
            controller.Tick(obs, Now.AddMilliseconds(300));
            Check(input.Clicks.Count == 0, "Mouse-quiet interval was skipped");
            controller.Tick(obs, Now.AddMilliseconds(350));
            Check(input.Clicks.Count == 1, "Stable pointer did not release input readiness");
            input.CursorPosition = new Point(input.CursorPosition.X + 3, input.CursorPosition.Y - 4);
            controller.Tick(obs, Now.AddMilliseconds(450));
            Check(input.Clicks.Count == 2 && controller.Enabled, "Small incidental mouse drift interrupted the move");
        }

        var (moving, movingInput) = Create(false);
        moving.SetMode(AutoMoveMode.SemiAuto);
        moving.SetEnabled(true, "test");
        moving.RequestMove(obs, Now);
        for (int ms = 0; ms <= 1000; ms += 100)
        {
            movingInput.CursorPosition = new Point(ms, ms);
            moving.Tick(obs, Now.AddMilliseconds(ms));
        }
        Check(moving.Enabled && movingInput.Clicks.Count == 0, "Continuous pointer movement sent / queued a move");
        moving.Tick(obs, Now.AddSeconds(2));
        Check(movingInput.Clicks.Count == 0, "Expired moving-pointer press was replayed after motion stopped");
        Check(moving.RequestMove(obs, Now.AddSeconds(3)), "New key was not accepted after a motion-expired request");
        moving.Tick(obs, Now.AddSeconds(3));
        moving.Tick(obs, Now.AddMilliseconds(3200));
        movingInput.CursorPosition = new Point(2000, 2000);
        moving.Tick(obs, Now.AddMilliseconds(3300));
        Check(moving.Enabled && movingInput.Clicks.Count == 1, "Large pointer movement was ignored / prevented explicit retry");
        moving.Tick(obs, Now.AddMilliseconds(3500));
        Check(movingInput.Clicks.Count == 1, "Controller fought the user's deliberate pointer movement");
        Check(moving.RequestMove(obs, Now.AddSeconds(4)), "New key rejected after pointer interruption");

        var (unsafeInput, unsafeFake) = Create(false);
        unsafeInput.SetMode(AutoMoveMode.SemiAuto);
        unsafeInput.SetEnabled(true, "test");
        unsafeInput.RequestMove(obs, Now);
        unsafeFake.FailClick = true;
        unsafeFake.RequiresManualRecovery = true;
        StartClick(unsafeInput, obs);
        Check(!unsafeInput.Enabled, "Mouse release failure did not disarm Semi Auto");

        var (failedSource, failedSourceInput) = Create();
        failedSourceInput.FailClick = true;
        StartClick(failedSource, obs);
        Check(!failedSource.Enabled && failedSourceInput.Clicks.Count == 0, "Source failure sent input / remained armed in Full Auto");
        failedSourceInput.FailClick = false;
        failedSource.SetEnabled(true, "explicit re-enable");
        failedSource.Tick(obs, Now.AddSeconds(1));
        failedSource.Tick(obs, Now.AddMilliseconds(1200));
        failedSource.Tick(obs, Now.AddMilliseconds(1300));
        Check(failedSourceInput.Clicks.Count == 2, "Failed source click incorrectly latched the position as attempted");

        var (failedDestination, failedDestinationInput) = Create();
        StartClick(failedDestination, obs);
        failedDestinationInput.FailClick = true;
        failedDestination.Tick(obs, Now.AddMilliseconds(300));
        failedDestinationInput.FailClick = false;
        failedDestination.SetEnabled(true, "explicit re-enable");
        failedDestination.Tick(obs, Now.AddSeconds(1));
        failedDestination.Tick(obs, Now.AddMilliseconds(1200));
        Check(failedDestinationInput.Clicks.Count == 1, "Full Auto retried a partially executed move on re-enable");
    }

    private static void TestInputMetadataCorrections()
    {
        var obs = Observation();
        var corrected = obs with { Fen = Start.Replace("KQkq - 0 1", "- - 4 5") };
        var (controller, input) = Create();
        StartClick(controller, obs);
        controller.Tick(corrected, Now.AddMilliseconds(300));
        Check(controller.Enabled && input.Clicks.Count == 2, "Metadata-only normalization interrupted the source/destination sequence");
        controller.Tick(corrected, Now.AddSeconds(4));
        controller.SetEnabled(true, "explicit re-enable");
        controller.Tick(corrected, Now.AddSeconds(5));
        controller.Tick(corrected, Now.AddSeconds(6));
        Check(input.Clicks.Count == 2, "Metadata-only normalization bypassed the Full Auto attempt latch");
    }

    private static void TestSpamAndPrematureBoardChanges()
    {
        var obs = Observation();
        var expected = Observation(Predict(Start, "e2e4")!, "e7e5");
        foreach (bool semi in new[] { false, true })
        {
            var input = new FakeInput();
            var logs = new List<string>();
            var controller = new AutoMoveController(input, Predict, IsReply, logs.Add);
            if (semi) controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "test");
            if (semi) controller.RequestMove(obs, Now);
            StartClick(controller, obs);
            int version = controller.KeyContextVersion;
            controller.Tick(expected, Now.AddMilliseconds(225));
            Check(input.Clicks.Count == 1 && controller.PendingObservation == null && controller.Enabled == semi,
                "Premature board change was not cancelled before destination input");
            Check(!logs.Any(line => line.StartsWith("[AUTO] confirmed ")),
                "Source selection was falsely reported as a completed move");
            Check(controller.KeyContextVersion != version, "Cancelled attempt did not invalidate queued key presses");
            for (int ms = 250; ms < 1000; ms += 25) controller.Tick(expected, Now.AddMilliseconds(ms));
            Check(controller.Enabled == semi && input.Clicks.Count == 1, "Premature board change replayed the pending request");
        }

        foreach (var changed in new AutoMoveObservation?[] { null, expected,
            obs with { Fen = Predict(Start, "d2d4")! }, obs with { Flipped = true },
            obs with { BoardBounds = new Rectangle(0, 0, 800, 800) } })
        {
            var (controller, input) = Create(false);
            controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "test");
            controller.RequestMove(obs, Now);
            StartClick(controller, obs);
            controller.Tick(changed, Now.AddMilliseconds(300));
            Check(controller.Enabled && input.Clicks.Count == 1, "Routine board interruption disarmed Semi Auto / clicked again");
            for (int ms = 400; ms < 1000; ms += 100) controller.Tick(obs, Now.AddMilliseconds(ms));
            Check(input.Clicks.Count == 1, "Cancelled key carried over when the original board returned");
            Check(controller.RequestMove(obs, Now.AddSeconds(1)), "Fresh key rejected after a board interruption");
        }

        var (spam, spamInput) = Create(false);
        spam.SetMode(AutoMoveMode.SemiAuto);
        spam.SetEnabled(true, "test");
        Check(spam.RequestMove(obs, Now), "First key rejected");
        spam.Tick(obs, Now);
        for (int ms = 1; ms <= 150; ms++) Check(!spam.RequestMove(obs, Now.AddMilliseconds(ms)), "Spam replaced the pending request");
        spam.Tick(obs, Now.AddMilliseconds(200));
        for (int ms = 201; ms < 275; ms++) Check(!spam.RequestMove(obs, Now.AddMilliseconds(ms)), "Spam replaced the selected move");
        spam.Tick(obs, Now.AddMilliseconds(300));
        for (int ms = 301; ms < 400; ms++) Check(!spam.RequestMove(obs, Now.AddMilliseconds(ms)), "Spam queued a second sequence");
        spam.Tick(expected, Now.AddMilliseconds(400));
        spam.Tick(expected, Now.AddSeconds(1));
        Check(spam.Enabled && spamInput.Clicks.Count == 2, "Spam disarmed Semi Auto or carried input into the next turn");

        var (advanced, advancedInput) = Create(false);
        advanced.SetMode(AutoMoveMode.SemiAuto);
        advanced.SetEnabled(true, "test");
        advanced.RequestMove(obs, Now);
        StartClick(advanced, obs);
        advanced.Tick(obs, Now.AddMilliseconds(300));
        var otherMove = Observation(Predict(Start, "d2d4")!, "d7d5");
        advanced.Tick(otherMove, Now.AddMilliseconds(400));
        Check(advanced.Enabled && advancedInput.Clicks.Count == 2, "Different committed move disarmed Semi Auto");
        Check(advanced.RequestMove(otherMove, Now.AddMilliseconds(450)), "Different committed move left a stale confirmation delay");
        advanced.Tick(otherMove, Now.AddMilliseconds(450));
        advanced.Tick(otherMove, Now.AddMilliseconds(650));
        advanced.Tick(otherMove, Now.AddMilliseconds(750));
        Check(advancedInput.Clicks.Count == 4, "Fresh key on the new position was lost");
    }

    private static void TestSourceStagePublication()
    {
        var (controller, input) = Create();
        input.BeforeClick = () =>
        {
            Check(controller.HasPendingInput && controller.PendingObservation != null,
                "Source selection became visible before its input guard was published");
            Check(!controller.IsCompletingInput,
                "Initial native input bypassed the fresh board check before sending its source click");
        };
        StartClick(controller, Observation());
        Check(input.Clicks.Count == 1, "Source input failed while publishing the selection guard");
        input.BeforeClick = null;
        controller.Tick(Observation(), Now.AddMilliseconds(300));
        Check(input.Clicks.Count == 2, "Published source guard stranded destination input");
    }

    private static void TestRejectedSuggestions()
    {
        foreach (var bad in new[] {
            Observation(move: "e2e5"), Observation(move: "e2z4"),
            Observation() with { BoardBounds = new Rectangle(0, 0, 70, 70) },
            Observation("4r2k/8/8/8/8/8/4R3/4K3 w - - 0 1", "e2d2") })
        {
            int predictions = 0;
            var input = new FakeInput();
            var logs = new List<string>();
            var controller = new AutoMoveController(input, (fen, move) => { predictions++; return Predict(fen, move); }, IsReply, logs.Add);
            var rejected = new List<string>();
            controller.SuggestionRejected += (_, reason) => rejected.Add(reason);
            controller.SetEnabled(true, "test");
            StartClick(controller, bad);
            int version = controller.KeyContextVersion;
            int initialPredictions = predictions;
            for (int ms = 225; ms < 10000; ms += 25) controller.Tick(bad, Now.AddMilliseconds(ms));
            Check(controller.Enabled && input.Clicks.Count == 0, "Invalid suggestion sent input / disabled Full Auto");
            Check(rejected.Count == 1 && predictions == initialPredictions, "Rejected suggestion caused a validation / refresh loop");
            Check(controller.KeyContextVersion == version, "Unchanged rejected suggestion repeatedly invalidated key context");
            Check(logs.Single(l => l.StartsWith("[AUTO] suggestion rejected:")).Contains("fen="), "Rejected suggestion omitted its FEN");
            Check(rejected[0].Contains(bad.Move == "e2z4" || bad.BoardBounds.Width < 80 ? "coordinates" : "not legal"),
                "Coordinate and legal failures were not distinguished");
            controller.Tick(Observation(), Now.AddSeconds(10));
            controller.Tick(Observation(), Now.AddMilliseconds(10200));
            controller.Tick(Observation(), Now.AddMilliseconds(10300));
            Check(controller.Enabled && input.Clicks.Count == 2, "Valid replacement did not resume Full Auto");
        }

        const string castleFen = "4k3/8/8/8/8/8/8/4K2R w - - 0 1";
        var castle = Observation(castleFen, "e1g1");
        var (rights, rightsInput) = Create();
        StartClick(rights, castle);
        Check(rights.Enabled && rightsInput.Clicks.Count == 0, "Castling without rights bypassed validation");
        var withRights = castle with { Fen = castleFen.Replace(" w - -", " w K -") };
        rights.Tick(withRights, Now.AddMilliseconds(400));
        rights.Tick(withRights, Now.AddMilliseconds(600));
        rights.Tick(withRights, Now.AddMilliseconds(700));
        Check(rightsInput.Clicks.Count == 2, "Corrected castling metadata failed to release rejection quarantine");

        var (semi, semiInput) = Create(false);
        semi.SetMode(AutoMoveMode.SemiAuto);
        semi.SetEnabled(true, "test");
        var illegal = Observation(move: "e2e5");
        semi.RequestMove(illegal, Now);
        StartClick(semi, illegal);
        semi.Tick(Observation(), Now.AddMilliseconds(400));
        semi.Tick(Observation(), Now.AddMilliseconds(600));
        semi.Tick(Observation(), Now.AddMilliseconds(700));
        Check(semi.Enabled && semiInput.Clicks.Count == 0, "Rejected Semi Auto press carried over to its valid replacement");
        Check(semi.RequestMove(Observation(), Now.AddMilliseconds(800)), "Fresh key rejected after invalid suggestion");
        semi.Tick(Observation(), Now.AddMilliseconds(800));
        semi.Tick(Observation(), Now.AddMilliseconds(1000));
        semi.Tick(Observation(), Now.AddMilliseconds(1100));
        Check(semiInput.Clicks.Count == 2, "Fresh Semi Auto key failed after a valid replacement");
    }

    private static void TestExternalCastlingMetadata()
    {
        string firstMove = Predict(Start, "e2e4")!;
        string acquired = MergeDetected("", VisionFen(firstMove));
        Check(acquired.Split(' ')[2] == "KQkq", "Acquiring after 1.e4 discarded opening castling rights");
        string initial = MergeDetected("", VisionFen(Start));
        Check(initial.Split(' ')[2] == "KQkq", "Initial board did not seed opening castling rights");

        string expected = Start, confirmed = initial;
        string[] game = ["e2e4", "e7e5", "b1c3", "b8c6", "g1f3", "g8f6", "f1b5", "f8b4", "e1g1", "e8g8"];
        foreach (string move in game)
        {
            char side = expected.Split(' ')[1][0];
            string analysisFen = NormalizeAnalysis(confirmed, side);
            Check(analysisFen.Split(' ')[2] == confirmed.Split(' ')[2], "Analysis invented castling rights independently");
            Check(Predict(analysisFen, move) != null, "Analysis rejected the logged game move: " + move);
            confirmed = (string)App.GetMethod("FenWithSideToMove", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [confirmed, side])!;
            var (controller, input) = Create();
            controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "external opening regression");
            var observation = Observation(confirmed, move);
            controller.RequestMove(observation, Now);
            StartClick(controller, observation);
            controller.Tick(observation, Now.AddMilliseconds(300));
            Check(input.Clicks.Count == 2, "Auto Move stalled on the logged game move: " + move);
            expected = Predict(expected, move)!;
            confirmed = MergeDetected(confirmed, VisionFen(expected));
            Check(confirmed.Split(' ')[2] == expected.Split(' ')[2], "Vision dropped surviving rights after: " + move);
            confirmed = (string)App.GetMethod("FenWithSideToMove", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [confirmed, expected.Split(' ')[1][0]])!;
            controller.Tick(Observation(confirmed, ""), Now.AddMilliseconds(400));
            Check(controller.PendingObservation == null && controller.Enabled, "Logged move did not confirm: " + move);
        }

        foreach (string[] moves in new[] { new[] { "e1e2", "e8e7", "e2e1", "e7e8" },
            new[] { "h1h2", "a8a7", "h2h1", "a7a8" } })
        {
            expected = confirmed = "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1";
            foreach (string move in moves)
            {
                expected = Predict(expected, move)!;
                confirmed = MergeDetected(confirmed, VisionFen(expected));
                Check(confirmed.Split(' ')[2] == expected.Split(' ')[2], "Lost castling rights returned after: " + move);
            }
            Check(NormalizeAnalysis(confirmed, null).Split(' ')[2] == expected.Split(' ')[2],
                "Analysis restored castling rights after a king/rook returned home");
        }

        const string unknown = "r3k2r/8/8/8/8/8/8/R3K2R w - - 0 1";
        Check(MergeDetected("", unknown).Split(' ')[2] == "-", "Midgame acquisition guessed hidden castling history");
        Check(NormalizeAnalysis(unknown, null) == unknown, "Explicit no-castling setup gained rights in analysis");
        Check(Predict(NormalizeAnalysis(unknown, 'w'), "e1g1") == null, "Unknown/lost rights bypassed move validation");
        Check(MergeDetected(confirmed, VisionFen(Start)).Split(' ')[2] == "KQkq", "New game inherited previous game's lost rights");

        foreach (var (fen, move) in new[] {
            ("4kr1r/8/8/8/8/8/8/4K2R w K - 0 1", "e1g1"),
            ("4r2k/8/8/8/8/8/8/4K2R w K - 0 1", "e1g1"),
            ("4k3/8/8/8/8/8/8/4KB1R w K - 0 1", "e1g1"),
            ("r3k2r/8/8/8/8/8/8/4KR2 b kq - 0 1", "e8g8") })
        {
            var (controller, input) = Create();
            controller.SetMode(AutoMoveMode.SemiAuto);
            controller.SetEnabled(true, "illegal castle regression");
            var sample = Observation(NormalizeAnalysis(fen, null), move);
            controller.RequestMove(sample, Now);
            StartClick(controller, sample);
            Check(input.Clicks.Count == 0, "Castling out of/through check or through an occupied square sent input");
        }
        const string beforeRookCapture = "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1";
        string afterRookCapture = Predict(beforeRookCapture, "a1a8")!;
        Check(MergeDetected(beforeRookCapture, VisionFen(afterRookCapture)).Split(' ')[2] == afterRookCapture.Split(' ')[2],
            "Capturing a home rook did not remove its castling right");

        static string VisionFen(string fen)
        {
            var parts = fen.Split(' ');
            parts[1] = "w";
            parts[2] = "-";
            parts[3] = "-";
            parts[4] = "0";
            parts[5] = "1";
            return string.Join(' ', parts);
        }
        static string MergeDetected(string previous, string detected) => (string)App
            .GetMethod("MergeDetectedFenWithHistory", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [previous, detected])!;
        static string NormalizeAnalysis(string fen, char? side) => (string)App
            .GetMethod("NormalizeAnalysisFen", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [fen, side])!;
    }

    private sealed class FakeInput : IAutoMoveInput
    {
        public readonly List<Point> Clicks = new();
        public readonly List<Point> Travel = new();
        public Point? Picker;
        public Point? FindPromotionChoice(AutoMoveObservation observation, Point destination) => Picker;
        public bool TryMovePointer(AutoMoveObservation observation, Point point)
        {
            if (!Ready) return false;
            Travel.Add(point);
            CursorPosition = point;
            return true;
        }
        public bool Ready = true;
        public bool FailClick;
        public bool RequiresManualRecovery { get; set; }
        public Func<AutoMoveObservation, bool>? Readiness;
        public Action? BeforeClick;
        public Point CursorPosition { get; set; }
        public bool IsReady(AutoMoveObservation observation) => Ready && (Readiness?.Invoke(observation) ?? true);
        public bool TryClick(AutoMoveObservation observation, Point point)
        {
            if (!IsReady(observation) || FailClick) return false;
            BeforeClick?.Invoke();
            Clicks.Add(point);
            CursorPosition = point;
            return true;
        }
    }
}
